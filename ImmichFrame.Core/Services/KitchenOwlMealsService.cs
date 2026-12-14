using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ImmichFrame.Core.Interfaces;
using ImmichFrame.Core.Models;
using Microsoft.Extensions.Logging;

namespace ImmichFrame.Core.Services;

/// <summary>
/// Reads the meal planner of one KitchenOwl household and keeps the next meals. The API token stays
/// on the server: the client gets only the meal list.
/// </summary>
/// <remarks>
/// Uses a KitchenOwl long-lived token (Settings → Profile → Sessions). Recipes come from
/// GET /api/household/{id}/planner. The free-text meals ("Dinner at X") come from
/// GET /api/household/{id}/planner/notes, which only forks that have them answer: a 404 there is
/// ignored and only the recipes show. A planned day is a UTC midnight timestamp in milliseconds.
/// </remarks>
public class KitchenOwlMealsService : IKitchenOwlService
{
    /// <summary>The named HttpClient. Program.cs sets its timeout and turns off redirects.</summary>
    public const string HttpClientName = "KitchenOwl";

    private const int MaxMealsLimit = 10;

    // The slot is over from this local time on, so it is no longer "next". "any" lasts the whole day.
    private static readonly TimeOnly BreakfastEnds = new(11, 0);
    private static readonly TimeOnly LunchEnds = new(16, 0);
    private static readonly TimeOnly DinnerEnds = new(23, 0);

    private static readonly string[] MealOrder = ["breakfast", "lunch", "dinner", "any"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private readonly IServerBehaviorSettings _settings;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<KitchenOwlMealsService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private Snapshot? _snapshot;

    public KitchenOwlMealsService(
        IServerBehaviorSettings settings,
        IHttpClientFactory httpClientFactory,
        ILogger<KitchenOwlMealsService> logger,
        TimeProvider? timeProvider = null)
    {
        _settings = settings;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<KitchenOwlMeals> GetMeals(CancellationToken cancellationToken = default)
    {
        var baseUrl = _settings.KitchenOwlUrl?.Trim().TrimEnd('/');
        var token = _settings.KitchenOwlApiToken?.Trim();
        if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(token))
        {
            return new KitchenOwlMeals { Enabled = false };
        }

        var source = new Source(baseUrl, token, _settings.KitchenOwlHouseholdId?.Trim() ?? string.Empty);
        var snapshot = await GetSnapshot(source, cancellationToken);
        return Select(snapshot);
    }

    private async Task<Snapshot?> GetSnapshot(Source source, CancellationToken cancellationToken)
    {
        if (IsCurrent(_snapshot, source))
        {
            return _snapshot;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            // Another request can have refreshed it while this one waited.
            var previous = _snapshot;
            if (IsCurrent(previous, source))
            {
                return previous;
            }

            try
            {
                var client = _httpClientFactory.CreateClient(HttpClientName);
                var household = source.HouseholdId.Length > 0
                    ? source.HouseholdId
                    : await FirstHousehold(client, source, cancellationToken);
                var plans = await Get<List<ApiPlan>>(client, source,
                    $"/api/household/{Uri.EscapeDataString(household)}/planner", cancellationToken);
                var notes = await LoadNotes(client, source, household, cancellationToken);
                _snapshot = new Snapshot(source, _timeProvider.GetUtcNow(), plans, notes);
                return _snapshot;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsKitchenOwlFailure(ex))
            {
                if (previous != null && previous.Source.Equals(source))
                {
                    // Keep the last good list. Its age is not reset, so the next request tries again.
                    _logger.LogWarning("KitchenOwl request failed ({Reason}); showing the meals read at {FetchedAt:u}",
                        Describe(ex), previous.FetchedAt);
                    return previous;
                }

                _logger.LogWarning("KitchenOwl request failed ({Reason}); no meals to show", Describe(ex));
                return null;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private bool IsCurrent(Snapshot? snapshot, Source source)
    {
        if (snapshot == null || !snapshot.Source.Equals(source))
        {
            return false;
        }

        var refresh = TimeSpan.FromMinutes(Math.Clamp(_settings.KitchenOwlRefreshMinutes, 1, 1440));
        return _timeProvider.GetUtcNow() - snapshot.FetchedAt < refresh;
    }

    private async Task<string> FirstHousehold(HttpClient client, Source source, CancellationToken cancellationToken)
    {
        var households = await Get<List<ApiHousehold>>(client, source, "/api/household", cancellationToken);
        if (households.Count == 0)
        {
            throw new KitchenOwlApiException(404);
        }

        return households[0].Id.ToString();
    }

    private async Task<List<ApiNote>> LoadNotes(HttpClient client, Source source, string household,
        CancellationToken cancellationToken)
    {
        // Upstream KitchenOwl has no text meals: the endpoint is a 404 there and the recipes still show.
        var since = new DateTimeOffset(_timeProvider.GetLocalNow().Date, TimeSpan.Zero).ToUnixTimeMilliseconds();
        try
        {
            return await Get<List<ApiNote>>(client, source,
                $"/api/household/{Uri.EscapeDataString(household)}/planner/notes?from={since}", cancellationToken);
        }
        catch (KitchenOwlApiException ex) when (ex.StatusCode == 404)
        {
            _logger.LogDebug("KitchenOwl has no text meals (planner/notes answered 404)");
            return new List<ApiNote>();
        }
    }

    private static async Task<T> Get<T>(HttpClient client, Source source, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source.BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", source.Token);

        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new KitchenOwlApiException((int)response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
               ?? throw new JsonException("Empty response");
    }

    private KitchenOwlMeals Select(Snapshot? snapshot)
    {
        var result = new KitchenOwlMeals
        {
            Enabled = true,
            HideWhenEmpty = _settings.KitchenOwlHideWhenEmpty,
            Opacity = Math.Clamp(_settings.KitchenOwlOpacity, 0, 100),
        };
        if (snapshot == null)
        {
            return result;
        }

        var localNow = _timeProvider.GetLocalNow();
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var time = TimeOnly.FromDateTime(localNow.DateTime);

        var entries = new List<(DateOnly Day, string Meal, string Name)>();
        foreach (var plan in snapshot.Plans)
        {
            if (plan.Recipe?.Name is { Length: > 0 } name)
            {
                entries.Add((DayOf(plan.CookingDate), NormalizeMeal(plan.Meal), name.Trim()));
            }
        }

        foreach (var note in snapshot.Notes)
        {
            if (!string.IsNullOrWhiteSpace(note.Text))
            {
                entries.Add((DayOf(note.CookingDate), NormalizeMeal(note.Meal), note.Text.Trim()));
            }
        }

        var slots = entries
            .Where(e => _settings.KitchenOwlShowBreakfast || e.Meal != "breakfast")
            .Where(e => e.Day > today || (e.Day == today && !HasEnded(e.Meal, time)))
            .GroupBy(e => (e.Day, e.Meal))
            .OrderBy(g => g.Key.Day)
            .ThenBy(g => Array.IndexOf(MealOrder, g.Key.Meal))
            .Take(Math.Clamp(_settings.KitchenOwlMaxMeals, 1, MaxMealsLimit));

        result.Meals = slots.Select(g => new KitchenOwlMeal
        {
            Date = g.Key.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            DaysAhead = g.Key.Day.DayNumber - today.DayNumber,
            Meal = g.Key.Meal,
            Names = g.Select(e => e.Name).Distinct().ToList(),
        }).ToList();
        return result;
    }

    private static DateOnly DayOf(long cookingDateMs) =>
        DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(cookingDateMs).UtcDateTime);

    private static string NormalizeMeal(string? meal)
    {
        var value = meal?.Trim().ToLowerInvariant();
        return Array.IndexOf(MealOrder, value) >= 0 ? value! : "any";
    }

    private static bool HasEnded(string meal, TimeOnly now) => meal switch
    {
        "breakfast" => now >= BreakfastEnds,
        "lunch" => now >= LunchEnds,
        "dinner" => now >= DinnerEnds,
        _ => false,
    };

    private static bool IsKitchenOwlFailure(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or JsonException or KitchenOwlApiException;

    private static string Describe(Exception ex) => ex switch
    {
        KitchenOwlApiException { StatusCode: 401 or 403 or 422 } api => $"HTTP {api.StatusCode}: check KitchenOwlApiToken",
        KitchenOwlApiException { StatusCode: 404 } api => $"HTTP {api.StatusCode}: check KitchenOwlUrl and KitchenOwlHouseholdId",
        KitchenOwlApiException api => $"HTTP {api.StatusCode}",
        TaskCanceledException => "timeout",
        _ => ex.GetType().Name,
    };

    private sealed record Source(string BaseUrl, string Token, string HouseholdId);

    private sealed record Snapshot(Source Source, DateTimeOffset FetchedAt, List<ApiPlan> Plans, List<ApiNote> Notes);

    private sealed class KitchenOwlApiException(int statusCode) : Exception($"KitchenOwl API answered {statusCode}")
    {
        public int StatusCode { get; } = statusCode;
    }

    private sealed class ApiHousehold
    {
        public int Id { get; set; }
    }

    private sealed class ApiPlan
    {
        public long CookingDate { get; set; }
        public string? Meal { get; set; }
        public ApiRecipe? Recipe { get; set; }
    }

    private sealed class ApiRecipe
    {
        public string? Name { get; set; }
    }

    private sealed class ApiNote
    {
        public long CookingDate { get; set; }
        public string? Meal { get; set; }
        public string? Text { get; set; }
    }
}

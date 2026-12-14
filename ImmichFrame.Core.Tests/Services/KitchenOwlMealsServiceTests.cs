using System.Net;
using System.Text;
using ImmichFrame.Core.Interfaces;
using ImmichFrame.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

namespace ImmichFrame.Core.Tests.Services;

/// <summary>
/// Runs KitchenOwlMealsService against a fake HTTP handler and a fixed clock. The default "now" is
/// 2026-12-14 (a Monday) at 13:00 in a UTC+1 zone, so lunch is still ahead.
/// </summary>
[TestFixture]
public class KitchenOwlMealsServiceTests
{
    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.CreateCustomTimeZone("Test+1", TimeSpan.FromHours(1), "Test+1", "Test+1");

    private Mock<IServerBehaviorSettings> _settings = null!;
    private KoClock _time = null!;
    private KoHandler _handler = null!;

    [SetUp]
    public void Setup()
    {
        _settings = new Mock<IServerBehaviorSettings>();
        _settings.SetupGet(s => s.KitchenOwlUrl).Returns("http://kitchenowl.test/");
        _settings.SetupGet(s => s.KitchenOwlApiToken).Returns("secret-token");
        _settings.SetupGet(s => s.KitchenOwlHouseholdId).Returns("1");
        _settings.SetupGet(s => s.KitchenOwlMaxMeals).Returns(2);
        _settings.SetupGet(s => s.KitchenOwlRefreshMinutes).Returns(15);
        _time = new KoClock(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero), Zone);
    }

    private KitchenOwlMealsService CreateService(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        _handler = new KoHandler(respond);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(KitchenOwlMealsService.HttpClientName)).Returns(() => new HttpClient(_handler));
        return new KitchenOwlMealsService(_settings.Object, factory.Object, NullLogger<KitchenOwlMealsService>.Instance, _time);
    }

    // cooking_date is a UTC midnight in milliseconds, as KitchenOwl serialises it.
    private static long Day(int day) => new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static string Plan(int day, string meal, string recipe) =>
        $$$"""{"recipe_id":1,"cooking_date":{{{Day(day)}}},"meal":"{{{meal}}}","recipe":{"id":1,"name":"{{{recipe}}}"}}""";

    private static string Note(int day, string meal, string text) =>
        $$"""{"id":1,"cooking_date":{{Day(day)}},"meal":"{{meal}}","text":"{{text}}"}""";

    private static Func<HttpRequestMessage, HttpResponseMessage> KitchenOwl(string plans, string? notes = "")
    {
        return request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/planner/notes"))
            {
                return notes == null ? new HttpResponseMessage(HttpStatusCode.NotFound) : Json($"[{notes}]");
            }

            return path.EndsWith("/planner") ? Json($"[{plans}]") : Json("""[{"id":7,"name":"Casa"}]""");
        };
    }

    [TestCase(null, "t")]
    [TestCase("http://kitchenowl.test", null)]
    [TestCase("http://kitchenowl.test", " ")]
    public async Task NotConfigured_IsDisabled_AndSendsNoRequest(string? url, string? token)
    {
        _settings.SetupGet(s => s.KitchenOwlUrl).Returns(url);
        _settings.SetupGet(s => s.KitchenOwlApiToken).Returns(token);
        var service = CreateService(_ => throw new AssertionException("No request expected"));

        var result = await service.GetMeals();

        Assert.That(result.Enabled, Is.False);
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ShowsTheNextTwoMeals_SkippingPastDaysAndBreakfast()
    {
        var service = CreateService(KitchenOwl(string.Join(",",
            Plan(13, "dinner", "Yesterday"),
            Plan(14, "breakfast", "Toast"),
            Plan(14, "dinner", "Calabacín con pollo"),
            Plan(14, "lunch", "Ñoquis"),
            Plan(15, "lunch", "Lentejas"))));

        var result = await service.GetMeals();

        Assert.Multiple(() =>
        {
            Assert.That(result.Enabled, Is.True);
            Assert.That(result.Meals.Select(m => (m.Date, m.Meal, m.DaysAhead)), Is.EqualTo(new[]
            {
                ("2026-12-14", "lunch", 0), ("2026-12-14", "dinner", 0)
            }));
            Assert.That(result.Meals[0].Names, Is.EqualTo(new[] { "Ñoquis" }));
            Assert.That(result.Meals[1].Names, Is.EqualTo(new[] { "Calabacín con pollo" }));
        });
    }

    [Test]
    public async Task AfterLunchTime_TheNextMealsAreDinnerAndTomorrowsLunch()
    {
        _time = new KoClock(new DateTimeOffset(2026, 12, 14, 16, 30, 0, TimeSpan.Zero), Zone); // 17:30 local
        var service = CreateService(KitchenOwl(string.Join(",",
            Plan(14, "lunch", "Ñoquis"),
            Plan(14, "dinner", "Calabacín con pollo"),
            Plan(15, "lunch", "Lentejas"),
            Plan(15, "dinner", "Tortilla"))));

        var result = await service.GetMeals();

        Assert.That(result.Meals.Select(m => (m.DaysAhead, m.Meal)), Is.EqualTo(new[] { (0, "dinner"), (1, "lunch") }));
    }

    [Test]
    public async Task AfterDinnerTime_OnlyTomorrowIsLeft()
    {
        _time = new KoClock(new DateTimeOffset(2026, 12, 14, 22, 30, 0, TimeSpan.Zero), Zone); // 23:30 local
        var service = CreateService(KitchenOwl(string.Join(",",
            Plan(14, "dinner", "Calabacín con pollo"),
            Plan(15, "lunch", "Lentejas"),
            Plan(15, "dinner", "Tortilla"))));

        var result = await service.GetMeals();

        Assert.That(result.Meals.Select(m => (m.DaysAhead, m.Meal)), Is.EqualTo(new[] { (1, "lunch"), (1, "dinner") }));
    }

    [Test]
    public async Task TextMeals_JoinTheRecipes_AndSeveralInOneSlotAreOneMeal()
    {
        var service = CreateService(KitchenOwl(
            string.Join(",", Plan(14, "lunch", "Arroz"), Plan(14, "lunch", "Ensalada")),
            Note(14, "dinner", "Cena en Restaurante X")));

        var result = await service.GetMeals();

        Assert.Multiple(() =>
        {
            Assert.That(result.Meals, Has.Count.EqualTo(2));
            Assert.That(result.Meals[0].Names, Is.EqualTo(new[] { "Arroz", "Ensalada" }));
            Assert.That(result.Meals[1].Meal, Is.EqualTo("dinner"));
            Assert.That(result.Meals[1].Names, Is.EqualTo(new[] { "Cena en Restaurante X" }));
        });
    }

    [Test]
    public async Task UpstreamKitchenOwlWithoutTextMeals_StillShowsRecipes()
    {
        var service = CreateService(KitchenOwl(Plan(14, "lunch", "Ñoquis"), notes: null));

        var result = await service.GetMeals();

        Assert.That(result.Meals.Select(m => m.Names[0]), Is.EqualTo(new[] { "Ñoquis" }));
    }

    [Test]
    public async Task BreakfastAppearsWhenEnabled()
    {
        _settings.SetupGet(s => s.KitchenOwlShowBreakfast).Returns(true);
        _time = new KoClock(new DateTimeOffset(2026, 12, 14, 6, 0, 0, TimeSpan.Zero), Zone); // 07:00 local
        var service = CreateService(KitchenOwl(string.Join(",", Plan(14, "breakfast", "Toast"), Plan(14, "lunch", "Ñoquis"))));

        var result = await service.GetMeals();

        Assert.That(result.Meals.Select(m => m.Meal), Is.EqualTo(new[] { "breakfast", "lunch" }));
    }

    [Test]
    public async Task WithoutAHouseholdId_UsesTheFirstHousehold_AndSendsTheBearerToken()
    {
        _settings.SetupGet(s => s.KitchenOwlHouseholdId).Returns("");
        var service = CreateService(KitchenOwl(Plan(14, "lunch", "Ñoquis")));

        await service.GetMeals();

        Assert.Multiple(() =>
        {
            Assert.That(_handler.Requests.Select(r => r.RequestUri!.AbsolutePath), Does.Contain("/api/household/7/planner"));
            Assert.That(_handler.Requests.All(r => r.Headers.Authorization?.ToString() == "Bearer secret-token"), Is.True);
        });
    }

    [Test]
    public async Task ReusesTheSnapshotUntilTheRefreshInterval()
    {
        var service = CreateService(KitchenOwl(Plan(14, "lunch", "Ñoquis")));

        await service.GetMeals();
        var calls = _handler.Requests.Count;
        await service.GetMeals();
        Assert.That(_handler.Requests, Has.Count.EqualTo(calls));

        _time.Advance(TimeSpan.FromMinutes(16));
        await service.GetMeals();
        Assert.That(_handler.Requests, Has.Count.GreaterThan(calls));
    }

    [Test]
    public async Task WhenKitchenOwlFails_KeepsTheLastGoodList()
    {
        var failing = false;
        var good = KitchenOwl(Plan(14, "lunch", "Ñoquis"));
        var service = CreateService(r => failing ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : good(r));

        await service.GetMeals();
        failing = true;
        _time.Advance(TimeSpan.FromMinutes(16));
        var result = await service.GetMeals();

        Assert.That(result.Meals.Select(m => m.Names[0]), Is.EqualTo(new[] { "Ñoquis" }));
    }

    [Test]
    public async Task WhenKitchenOwlFailsAtFirst_ShowsNothing_WithoutThrowing()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));

        var result = await service.GetMeals();

        Assert.Multiple(() =>
        {
            Assert.That(result.Enabled, Is.True);
            Assert.That(result.Meals, Is.Empty);
        });
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class KoHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class KoClock(DateTimeOffset start, TimeZoneInfo zone) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override TimeZoneInfo LocalTimeZone => zone;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}

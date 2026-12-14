namespace ImmichFrame.Core.Models;

/// <summary>
/// The KitchenOwl overlay: the next meals of the household planner.
/// </summary>
public class KitchenOwlMeals
{
    /// <summary>False when no URL or API token is set. The client then shows nothing.</summary>
    public bool Enabled { get; set; }

    public List<KitchenOwlMeal> Meals { get; set; } = new();

    public bool HideWhenEmpty { get; set; }

    /// <summary>Background opacity of the card in percent, 0 to 100.</summary>
    public int Opacity { get; set; } = 90;
}

public class KitchenOwlMeal
{
    /// <summary>The planned day, yyyy-MM-dd, in the server time zone.</summary>
    public string Date { get; set; } = string.Empty;

    /// <summary>0 for today, 1 for tomorrow.</summary>
    public int DaysAhead { get; set; }

    /// <summary>breakfast, lunch, dinner or any (a meal without a slot).</summary>
    public string Meal { get; set; } = "any";

    /// <summary>What is planned in that slot: recipe names and text meals, in planner order.</summary>
    public List<string> Names { get; set; } = new();
}

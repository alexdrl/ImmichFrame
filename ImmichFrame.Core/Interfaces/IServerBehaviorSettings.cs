namespace ImmichFrame.Core.Interfaces
{
    public interface IServerBehaviorSettings
    {
        public List<string> Webcalendars { get; }
        public int RefreshAlbumPeopleInterval { get; }
        // preview | fullsize | original (Models.ImageSize). Server-side only: the client just gets the image.
        public string ImageSize { get; }
        public string? WeatherApiKey { get; }
        // Todoist overlay: tasks of one project that are due today or overdue. Server-side only:
        // the token never goes to the client.
        public string? TodoistApiToken { get; }
        public string? TodoistProjectId { get; }
        public bool TodoistShowOverdue { get; }
        public int TodoistMaxTasks { get; }
        public bool TodoistHideWhenEmpty { get; }
        public int TodoistRefreshMinutes { get; }
        // Background opacity of the overlay cards, 0 (text only) to 100 (solid).
        public int TodoistOpacity { get; }
        // KitchenOwl meals overlay: the next meals of the KitchenOwl planner. Server-side only: the
        // token never goes to the client.
        public string? KitchenOwlUrl { get; }
        public string? KitchenOwlApiToken { get; }
        public string? KitchenOwlHouseholdId { get; }
        public int KitchenOwlMaxMeals { get; }
        public bool KitchenOwlShowBreakfast { get; }
        public bool KitchenOwlHideWhenEmpty { get; }
        public int KitchenOwlRefreshMinutes { get; }
        // Background opacity of the overlay card, 0 (text only) to 100 (solid).
        public int KitchenOwlOpacity { get; }
        public string? WeatherLatLong { get; }
        public string? UnitSystem { get; }
        public string? Webhook { get; }
        public string? AuthenticationSecret { get; }
        public string? AdminPassword { get; }
    }
}

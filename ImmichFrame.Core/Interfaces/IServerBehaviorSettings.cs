namespace ImmichFrame.Core.Interfaces
{
    public interface IServerBehaviorSettings
    {
        public List<string> Webcalendars { get; }
        public int RefreshAlbumPeopleInterval { get; }
        public string? WeatherApiKey { get; }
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

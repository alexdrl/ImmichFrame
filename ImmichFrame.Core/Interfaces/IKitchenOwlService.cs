using ImmichFrame.Core.Models;

namespace ImmichFrame.Core.Interfaces;

public interface IKitchenOwlService
{
    /// <summary>
    /// The next meals of the KitchenOwl planner that are still ahead: the slots of today whose time
    /// has not passed, then the following days, up to KitchenOwlMaxMeals.
    /// </summary>
    Task<KitchenOwlMeals> GetMeals(CancellationToken cancellationToken = default);
}

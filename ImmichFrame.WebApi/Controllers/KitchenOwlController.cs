using ImmichFrame.Core.Interfaces;
using ImmichFrame.Core.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImmichFrame.WebApi.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class KitchenOwlController : ControllerBase
    {
        private readonly ILogger<KitchenOwlController> _logger;
        private readonly IKitchenOwlService _kitchenOwlService;

        public KitchenOwlController(ILogger<KitchenOwlController> logger, IKitchenOwlService kitchenOwlService)
        {
            _logger = logger;
            _kitchenOwlService = kitchenOwlService;
        }

        [HttpGet(Name = "GetKitchenOwlMeals")]
        public async Task<KitchenOwlMeals> GetKitchenOwlMeals(string clientIdentifier = "", CancellationToken cancellationToken = default)
        {
            var sanitizedClientIdentifier = clientIdentifier.SanitizeString();
            _logger.LogDebug("KitchenOwl meals requested by '{sanitizedClientIdentifier}'", sanitizedClientIdentifier);
            return await _kitchenOwlService.GetMeals(cancellationToken);
        }
    }
}

using LibraryManagement.Auth.Extensions;
using LibraryManagement.Models.DTOs.Auth;
using LibraryManagement.Models.DTOs.Students;
using LibraryManagement.Models.Enums;
using LibraryManagement.Models.Exceptions;
using LibraryManagement.Services.IServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibraryManagement.API.Controllers
{
    [Route("api/profile")]
    [ApiController]
    [Authorize(Roles = nameof(UserRole.Student))]
    public class ProfileController : ControllerBase
    {
        private readonly IProfileService _profileService;

        public ProfileController(IProfileService profileService)
        {
            _profileService = profileService;
        }

        [HttpPut]
        public async Task<ActionResult<UserProfileDto>> Update(UpdateOwnProfileRequest request, CancellationToken cancellationToken)
        {
            return Ok(await _profileService.UpdateOwnAsync(User.GetUserId(), request, cancellationToken));
        }

        [HttpPost("photo")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<ActionResult<UserProfileDto>> UploadPhoto(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length == 0)
            {
                throw new BadRequestException("Choose an image to upload.");
            }

            await using var stream = file.OpenReadStream();
            var userId = User.GetUserId();
            return Ok(await _profileService.UploadPhotoAsync(userId, userId, stream, file.FileName, file.Length, cancellationToken));
        }
    }
}

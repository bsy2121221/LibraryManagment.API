using LibraryManagement.Models.DTOs.Auth;
using LibraryManagement.Models.DTOs.Students;

namespace LibraryManagement.Services.IServices
{
    // Student self-service profile (and shared photo upload used by admin too)
    public interface IProfileService
    {
        Task<UserProfileDto> UpdateOwnAsync(int userId, UpdateOwnProfileRequest request, CancellationToken cancellationToken = default);
        Task<UserProfileDto> UploadPhotoAsync(int actingUserId, int targetUserId, Stream content, string fileName, long length, CancellationToken cancellationToken = default);
    }
}

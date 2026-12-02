using LibraryManagement.Models.DTOs.Auth;
using LibraryManagement.Models.DTOs.Students;

namespace LibraryManagement.Services.IServices
{
    // Self-service profile for students and admins (photo upload also used when admin edits a student)
    public interface IProfileService
    {
        Task<UserProfileDto> UpdateOwnAsync(int userId, UpdateOwnProfileRequest request, CancellationToken cancellationToken = default);
        Task<UserProfileDto> UploadPhotoAsync(int actingUserId, int targetUserId, Stream content, string fileName, long length, CancellationToken cancellationToken = default);
        Task ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken cancellationToken = default);
    }
}

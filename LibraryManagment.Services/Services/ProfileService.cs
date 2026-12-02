using LibraryManagement.Auth.Services;
using LibraryManagement.DataAccess.IRepositories;
using LibraryManagement.Models.DTOs.Auth;
using LibraryManagement.Models.DTOs.Students;
using LibraryManagement.Models.Entities;
using LibraryManagement.Models.Enums;
using LibraryManagement.Models.Exceptions;
using LibraryManagement.Models.Options;
using LibraryManagement.Services.IServices;
using LibraryManagement.Services.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LibraryManagement.Services.Services
{
    public class ProfileService : IProfileService
    {
        private readonly IUserRepository _userRepository;
        private readonly IRefreshTokenRepository _refreshTokenRepository;
        private readonly IPasswordHasher _passwordHasher;
        private readonly IMediaStorage _storage;
        private readonly StorageOptions _options;
        private readonly ILogger<ProfileService> _logger;

        public ProfileService(
            IUserRepository userRepository,
            IRefreshTokenRepository refreshTokenRepository,
            IPasswordHasher passwordHasher,
            IMediaStorage storage,
            IOptions<StorageOptions> options,
            ILogger<ProfileService> logger)
        {
            _userRepository = userRepository;
            _refreshTokenRepository = refreshTokenRepository;
            _passwordHasher = passwordHasher;
            _storage = storage;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<UserProfileDto> UpdateOwnAsync(int userId, UpdateOwnProfileRequest request, CancellationToken cancellationToken = default)
        {
            var current = await GetSelfOrThrowAsync(userId, cancellationToken);
            if (!current.IsActive)
            {
                throw new ConflictException("This account is deactivated.");
            }

            var address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
            if (current.Role == UserRole.Student && (address is null || address.Length < 5))
            {
                throw new BadRequestException("Enter a valid address (at least 5 characters).");
            }

            await _userRepository.UpdateOwnProfileAsync(new User
            {
                Id = userId,
                FullName = request.FullName.Trim(),
                Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
                Address = address
            }, cancellationToken);

            _logger.LogInformation("User {UserId} updated their profile", userId);
            return UserProfileDto.FromEntity(await GetSelfOrThrowAsync(userId, cancellationToken));
        }

        public async Task ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
        {
            var user = await GetSelfOrThrowAsync(userId, cancellationToken);
            if (!_passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
            {
                throw new BadRequestException("The current password is incorrect.");
            }
            if (request.NewPassword == request.CurrentPassword)
            {
                throw new BadRequestException("Choose a new password that is different from the current one.");
            }

            await _userRepository.UpdatePasswordAsync(userId, _passwordHasher.Hash(request.NewPassword), cancellationToken);
            await _refreshTokenRepository.RevokeAllForUserAsync(userId, cancellationToken);
            _logger.LogInformation("User {UserId} changed their password", userId);
        }

        public async Task<UserProfileDto> UploadPhotoAsync(int actingUserId, int targetUserId, Stream content, string fileName, long length, CancellationToken cancellationToken = default)
        {
            // Self-upload: any active user. Admin uploading for a student: target must be a student.
            if (actingUserId == targetUserId)
            {
                await GetSelfOrThrowAsync(targetUserId, cancellationToken);
            }
            else
            {
                await GetStudentOrThrowAsync(targetUserId, cancellationToken);
            }

            var maxBytes = _options.MaxUploadMb * 1024L * 1024L;
            if (length <= 0)
            {
                throw new BadRequestException("The file is empty.");
            }
            if (length > maxBytes)
            {
                throw new BadRequestException($"The image is too large. The limit is {_options.MaxUploadMb} MB.");
            }

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var format = DetectImageFormat(buffer.GetBuffer().AsSpan(0, (int)buffer.Length))
                ?? throw new BadRequestException("Only JPG, PNG, WEBP and GIF images can be uploaded.");

            var storedFileName = $"profiles/{targetUserId}-{Guid.NewGuid():N}{format.Extension}";
            buffer.Position = 0;
            var url = await _storage.SaveAsync(buffer, storedFileName, cancellationToken);

            string? previousUrl;
            try
            {
                previousUrl = await _userRepository.SetPhotoUrlAsync(targetUserId, url, cancellationToken);
            }
            catch
            {
                await _storage.DeleteAsync(storedFileName, CancellationToken.None);
                throw;
            }

            await TryDeleteStoredUrlAsync(previousUrl);

            _logger.LogInformation("User {ActingUserId} set photo for user {TargetUserId}", actingUserId, targetUserId);
            return UserProfileDto.FromEntity(
                actingUserId == targetUserId
                    ? await GetSelfOrThrowAsync(targetUserId, cancellationToken)
                    : await GetStudentOrThrowAsync(targetUserId, cancellationToken));
        }

        private async Task TryDeleteStoredUrlAsync(string? url)
        {
            var stored = _storage.StoredFileNameFromUrl(url);
            if (stored is null) return;
            try
            {
                await _storage.DeleteAsync(stored, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete previous profile photo {Url}", url);
            }
        }

        private async Task<User> GetSelfOrThrowAsync(int userId, CancellationToken cancellationToken)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user is null || (user.Role != UserRole.Student && user.Role != UserRole.Admin))
            {
                throw new NotFoundException("User not found.");
            }
            return user;
        }

        private async Task<User> GetStudentOrThrowAsync(int studentId, CancellationToken cancellationToken)
        {
            var user = await _userRepository.GetByIdAsync(studentId, cancellationToken);
            if (user is null || user.Role != UserRole.Student)
            {
                throw new NotFoundException("Student not found.");
            }
            return user;
        }

        private static ImageFormat? DetectImageFormat(ReadOnlySpan<byte> b)
        {
            if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return new(".jpg", "image/jpeg");
            if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
                return new(".png", "image/png");
            if (b.Length >= 6 && (b[..6].SequenceEqual("GIF87a"u8) || b[..6].SequenceEqual("GIF89a"u8)))
                return new(".gif", "image/gif");
            if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8))
                return new(".webp", "image/webp");
            return null;
        }

        private sealed record ImageFormat(string Extension, string ContentType);
    }
}

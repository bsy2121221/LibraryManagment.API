using System.ComponentModel.DataAnnotations;

namespace LibraryManagement.Models.DTOs.Auth
{
    public class ChangePasswordRequest
    {
        [Required, StringLength(100, MinimumLength = 8)]
        public string CurrentPassword { get; set; } = string.Empty;

        [Required, StringLength(100, MinimumLength = 8)]
        public string NewPassword { get; set; } = string.Empty;
    }
}

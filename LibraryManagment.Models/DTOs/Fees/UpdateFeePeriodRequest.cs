using System.ComponentModel.DataAnnotations;

namespace LibraryManagement.Models.DTOs.Fees
{
    public class UpdateFeePeriodRequest
    {
        [Required]
        public DateOnly? PeriodStart { get; set; }

        [Required]
        public DateOnly? PeriodEnd { get; set; }
    }
}

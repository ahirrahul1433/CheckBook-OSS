using System.Collections.Generic;

namespace CheckBook.Application.Masters.DTOs
{
    public class BulkDeleteRequestDto
    {
        public List<int> Ids { get; set; } = new();
    }

    public class BulkDeleteResultDto
    {
        public int DeletedCount { get; set; }
        public int FailedCount { get; set; }
    }
}

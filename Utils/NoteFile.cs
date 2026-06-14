using System;

namespace NoteTask.Utils
{
    public class NoteFile
    {
        public string? FileTitle { get; set; }
        public DateTime DateCreated { get; set; }
        public string? FileHash { get; set; }
        public EnumHelpers.Category Category { get; set; }
        public string? FileContent { get; set; }
    }
}

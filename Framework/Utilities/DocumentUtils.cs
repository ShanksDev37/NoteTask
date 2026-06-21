using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace NoteTask.Utils
{
    /// <summary>
    /// Provides helper methods for working with note files stored as JSON in a <see cref="StorageFolder"/>.
    /// </summary>
    /// <remarks>
    /// All members are static and intended for use by UI or background components that interact with the
    /// Windows.Storage APIs. I/O methods are asynchronous and return <see cref="Task"/> or <see cref="Task{TResult}"/>.
    /// Callers should handle storage-related exceptions where appropriate; some methods swallow exceptions by design
    /// and document that behavior.
    /// </remarks>
    public static class DocumentUtils
    {

        /// <summary>
        /// Saves a note to the specified <paramref name="saveLocation"/>. The note is stored as a JSON-serialized
        /// <see cref="NoteFile"/> instance.
        /// </summary>
        /// <param name="title">
        /// The filename/title to save the note under. If <c>null</c> or empty the method returns without saving.
        /// </param>
        /// <param name="content">
        /// The note content to save. If <c>null</c> or empty the method returns without saving.
        /// </param>
        /// <param name="saveLocation">The <see cref="StorageFolder"/> where the note file should be created or updated.</param>
        /// <param name="file">
        /// Optional existing <see cref="NoteFile"/> instance to update before saving.
        /// If <c>null</c>, a new <see cref="NoteFile"/> is created with <see cref="DateTime.Now"/> as <c>DateCreated</c>.
        /// If provided, the instance's title and content are updated.
        /// </param>
        /// <returns>A task that completes when the save operation finishes.</returns>
        /// <remarks>
        /// If a file with the given <paramref name="title"/> does not exist, or the supplied <paramref name="file"/>
        /// has a different <c>FileTitle</c>, the method creates/replaces the file using
        /// <see cref="CreationCollisionOption.ReplaceExisting"/>.
        /// The saved file contents are the JSON serialization of the <see cref="NoteFile"/>.
        /// </remarks>
        public static async Task SaveNoteFile(string title, string content, string hashableContent, StorageFolder saveLocation, NoteFile? file = null)
        {
            if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(content))
                return;

            var hash = GetHash(hashableContent);
            var saveFile = await FindNoteFile($"{title}.json", saveLocation);

            if (file == null)
            {
                file = new NoteFile
                {
                    FileTitle = title,
                    DateCreated = DateTime.Now,
                    FileContent = content,
                    FileHash = hash
                };
            }
            else
            {
                file.FileTitle = title;
                file.FileContent = content;
                file.FileHash = hash;
            }

            if (file.FileTitle != title || saveFile == null)
            {
                saveFile = await saveLocation.CreateFileAsync($"{title}.json",
                                 CreationCollisionOption.ReplaceExisting);
            }

            var json = JsonSerializer.Serialize(file);
            await FileIO.WriteTextAsync(saveFile, json);
        }

        /// <summary>
        /// Attempts to find a note file with the given <paramref name="title"/> in <paramref name="fileLocation"/>.
        /// </summary>
        /// <param name="title">The filename/title to look for. If <c>null</c> or empty, <c>null</c> is returned.</param>
        /// <param name="fileLocation">The folder to search for the file.</param>
        /// <returns>
        /// A <see cref="StorageFile"/> if an item with the specified <paramref name="title"/> exists and is a file;
        /// otherwise <c>null</c>.
        /// </returns>
        /// <remarks>
        /// This method uses <see cref="StorageFolder.TryGetItemAsync(string)"/> and casts the result to <see cref="StorageFile"/>.
        /// It does not explicitly catch storage exceptions; callers should handle exceptions from the underlying API if needed.
        /// </remarks>
        public static async Task<StorageFile?> FindNoteFile(string title, StorageFolder fileLocation)
        {
            if (string.IsNullOrEmpty(title))
                return null;

            var entry = await fileLocation.TryGetItemAsync(title) as StorageFile;
            return entry;
        }

        /// <summary>
        /// Reads the given <paramref name="file"/> as text and deserializes the JSON into a <see cref="NoteFile"/> instance.
        /// </summary>
        /// <param name="file">The <see cref="StorageFile"/> to read. Must not be <c>null</c>.</param>
        /// <returns>
        /// The deserialized <see cref="NoteFile"/>, or <c>null</c> if the JSON content is <c>null</c> or deserialization yields <c>null</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">If <paramref name="file"/> is <c>null</c>.</exception>
        /// <exception cref="System.IO.IOException">If reading the file fails.</exception>
        /// <exception cref="JsonException">If the file contents are not valid JSON for <see cref="NoteFile"/>.</exception>
        /// <remarks>
        /// This method delegates to <see cref="FileIO.ReadTextAsync(StorageFile)"/> and <see cref="JsonSerializer.Deserialize{T}(string)"/>.
        /// Callers should handle potential I/O and deserialization exceptions as appropriate.
        /// </remarks>
        public static async Task<NoteFile?> LoadNoteFile(StorageFile file)
        {
            string json = await FileIO.ReadTextAsync(file);
            return JsonSerializer.Deserialize<NoteFile>(json);
        }

        /// <summary>
        /// Deletes the specified <paramref name="file"/> from storage.
        /// </summary>
        /// <param name="file">The <see cref="StorageFile"/> to delete. If <c>null</c>, the method returns immediately.</param>
        /// <returns>A task that completes when the delete operation finishes (or immediately if <paramref name="file"/> is <c>null</c>).</returns>
        /// <remarks>
        /// This method catches and logs exceptions thrown during deletion (it does not rethrow them).
        /// Use this if deletion failures should not surface to the caller; otherwise perform deletion directly and handle exceptions.
        /// </remarks>
        public static async Task DeleteFile(StorageFile file)
        {
            if (file == null)
                return;

            try
            {
                await file.DeleteAsync();
            }
            catch (Exception ex)
            {
                // Handle exceptions as needed, e.g., log the error
                System.Diagnostics.Debug.WriteLine($"Error deleting file: {ex.Message}");
            }
        }

        /// <summary>
        /// Cleans RTF content before saving by trimming trailing carriage returns/line feeds and
        /// removing common trailing RTF control words that represent empty paragraphs or line breaks
        /// immediately before the final closing brace.
        /// </summary>
        /// <param name="entry">The RTF text to clean. If <c>null</c> or empty, it is returned unchanged.</param>
        /// <returns>
        /// The cleaned RTF text where trailing CR/LF characters are removed and trailing RTF controls such as
        /// <c>\par</c>, <c>\line</c>, <c>\tab</c>, and <c>\pard</c> immediately before the final <c>'}'</c> have been stripped.
        /// </returns>
        /// <remarks>
        /// This method:
        /// - Trims trailing '\r' and '\n'.
        /// - If the text appears to be RTF (starts with <c>"{\rtf"</c>), locates the last '}' and walks backwards,
        ///   removing trailing whitespace and the control words <c>\par</c>, <c>\line</c>, <c>\tab</c>, and <c>\pard</c>
        ///   when they appear immediately before the final brace.
        /// Example:
        /// - Input: <c>"{\rtf1 ... \par }"</c> -> trailing <c>\par</c> is removed so the content ends cleanly before the final brace.
        /// </remarks>
        public static string CleanText(string entry)
        {
            if (string.IsNullOrEmpty(entry))
                return entry;

            entry = entry.TrimEnd('\r', '\n');

            if (entry.StartsWith("{\\rtf", StringComparison.OrdinalIgnoreCase))
            {
                var lastBrace = entry.LastIndexOf('}');

                if (lastBrace <= 0)
                    return entry;

                var i = lastBrace - 1;

                while (i >= 0)
                {
                    if (char.IsWhiteSpace(entry[i]))
                    {
                        i--;
                        continue;
                    }

                    var removed = false;

                    if (i >= 3 && entry[i - 3] == '\\'
                        && entry.Substring(i - 3, 4).Equals("\\par", StringComparison.Ordinal))
                    {
                        i -= 4;
                        removed = true;
                    }
                    else if (i >= 4 && entry[i - 4] == '\\'
                            && entry.Substring(i - 4, 5).Equals("\\line", StringComparison.Ordinal))
                    {
                        i -= 5;
                        removed = true;
                    }
                    else if (i >= 3 && entry[i - 3] == '\\'
                            && entry.Substring(i - 3, 4).Equals("\\tab", StringComparison.Ordinal))
                    {
                        i -= 4;
                        removed = true;
                    }
                    else if (i >= 4 && entry[i - 4] == '\\'
                            && entry.Substring(i - 4, 5).Equals("\\pard", StringComparison.Ordinal))
                    {
                        i -= 5;
                        removed = true;
                    }

                    if (removed == false)
                        break;
                }

                if (i != lastBrace - 1)
                {
                    string suffix = entry.Substring(lastBrace);
                    return entry.Substring(0, i + 1) + suffix;
                }
            }

            return entry;
        }

        public static string GetHash(string entry)
        {
            if (string.IsNullOrEmpty(entry))
                return string.Empty;

            var inputBytes = Encoding.UTF8.GetBytes(entry);
            var hashBytes = SHA256.HashData(inputBytes);

            return Convert.ToHexString(hashBytes);
        }
    }
}

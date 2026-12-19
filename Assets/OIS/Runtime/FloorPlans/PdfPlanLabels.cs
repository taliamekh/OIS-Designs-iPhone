using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Ois.RoomPreview
{
    // Supplement native providers that do not expose PDF labels. Read only a common,
    // uncompressed /PageLabels /Nums dictionary near the file ends. Other PDF
    // structures retain the native label or ordinal used by the picker.
    internal static class PdfPlanLabels
    {
        static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);
        const int Window = 128 * 1024;

        internal static string[] Read(string path, PlanDocumentInfo info)
        {
            try
            {
                using var stream = File.OpenRead(path);
                using var reader = new BinaryReader(stream);
                byte[] head = reader.ReadBytes(Window);
                byte[] tail = stream.Length > Window ? ReadTail(stream, reader) : Array.Empty<byte>();
                var encoding = Encoding.GetEncoding(28591);
                string text = encoding.GetString(head) + "\n" + encoding.GetString(tail);
                var marker = Regex.Match(text, @"/PageLabels\s*(?<ref>\d+\s+\d+)\s+R|/PageLabels\s*(?<inline><<)", RegexOptions.None, Timeout);
                if (!marker.Success) return info.PageLabels;
                int start = marker.Index;
                if (marker.Groups["ref"].Success)
                {
                    string reference = Regex.Replace(marker.Groups["ref"].Value, @"\s+", @"\s+");
                    var referenced = Regex.Match(text, @"(?:\A|[\r\n])\s*" + reference + @"\s+obj\b", RegexOptions.None, Timeout);
                    if (!referenced.Success) return info.PageLabels;
                    start = referenced.Index + referenced.Length;
                }

                string window = text.Substring(start, Math.Min(8192, text.Length - start));
                var match = Regex.Match(window, @"/Nums\s*\[(?<list>(?:[^\[\]]|\([^)]*\)){0,4096})\]", RegexOptions.None, Timeout);
                if (!match.Success) return info.PageLabels;
                var entries = Regex.Matches(match.Groups["list"].Value,
                    @"(?<page>\d+)\s*<<(?<dict>[^<>]*)>>", RegexOptions.None, Timeout);
                var labels = new string[info.PageCount];
                if (info.PageLabels != null) Array.Copy(info.PageLabels, labels, Math.Min(info.PageLabels.Length, labels.Length));
                foreach (Match entry in entries)
                {
                    if (!int.TryParse(entry.Groups["page"].Value, out int page) || page >= labels.Length) continue;
                    var prefix = Regex.Match(entry.Groups["dict"].Value, @"/P\s*\((?<label>[^()\\]{1,80})\)", RegexOptions.None, Timeout);
                    if (prefix.Success) labels[page] = prefix.Groups["label"].Value;
                }
                return labels;
            }
            catch (Exception error) when (error is IOException or RegexMatchTimeoutException or ArgumentException)
            {
                return info.PageLabels;
            }
        }

        static byte[] ReadTail(FileStream stream, BinaryReader reader)
        {
            stream.Position = Math.Max(Window, stream.Length - Window);
            return reader.ReadBytes(Window);
        }
    }
}

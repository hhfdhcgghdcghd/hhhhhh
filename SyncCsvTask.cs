using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace CsvStrmLoader
{
    public class SyncCsvTask : IScheduledTask
    {
        private const string DefaultCsvUrl =
            "https://docs.google.com/spreadsheets/d/e/2PACX-1vQ5FVT7Kb9AtBvhke3lZdaoQOpcfQXSwTTXujxYjyYlLT9Kyb1NozTvyEOATaIULkiCK0vFgLpGiTth/pub?gid=1971947815&single=true&output=csv";

        private const string DefaultOutputFolder = "/storage/emulated/0/STRM_Movies";

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        private readonly ILogger _logger;

        public SyncCsvTask(ILogger logger)
        {
            _logger = logger;
        }

        public string Name => "Sync CSV to STRM";
        public string Key => "SyncCsvStrmTask";
        public string Description => "Downloads Google Sheets CSV and generates .strm files (and .nfo if poster/fanart exist).";
        public string Category => "Library";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfo.TriggerInterval,
                    IntervalTicks = TimeSpan.FromHours(6).Ticks
                }
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var config = Plugin.Instance?.Configuration;
            var csvUrl = string.IsNullOrWhiteSpace(config?.CsvUrl) ? DefaultCsvUrl : config.CsvUrl.Trim();
            var outputFolder = string.IsNullOrWhiteSpace(config?.OutputFolder)
                ? DefaultOutputFolder
                : config.OutputFolder.Trim();

            _logger.Info($"CsvStrmLoader: Fetching CSV from {csvUrl}");
            var csvText = await Http.GetStringAsync(csvUrl).ConfigureAwait(false);

            var rows = ParseCsv(csvText);
            if (rows.Count < 2)
            {
                _logger.Warn("CsvStrmLoader: CSV has no data rows.");
                return;
            }

            var headers = rows[0];
            int titleIdx = FindColumnIndex(headers, "title", "name", "movie_title", "movie");
            int urlIdx = FindColumnIndex(headers, "url", "stream_url", "stream", "link", "video_url");
            int posterIdx = FindColumnIndex(headers, "poster", "poster_url", "thumb", "thumbnail");
            int fanartIdx = FindColumnIndex(headers, "fanart", "fanart_url", "backdrop", "backdrop_url");

            if (titleIdx < 0 || urlIdx < 0)
            {
                _logger.Error("CsvStrmLoader: Could not find title or stream URL column in CSV header.");
                return;
            }

            Directory.CreateDirectory(outputFolder);

            int written = 0;
            for (int i = 1; i < rows.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var row = rows[i];
                var title = GetColumn(row, titleIdx)?.Trim();
                var streamUrl = GetColumn(row, urlIdx)?.Trim();

                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(streamUrl))
                {
                    continue;
                }

                var posterUrl = GetColumn(row, posterIdx)?.Trim();
                var fanartUrl = GetColumn(row, fanartIdx)?.Trim();

                var safeName = SanitizeFileName(title);
                var strmPath = Path.Combine(outputFolder, safeName + ".strm");
                File.WriteAllText(strmPath, streamUrl + Environment.NewLine, Encoding.UTF8);

                if (!string.IsNullOrWhiteSpace(posterUrl) || !string.IsNullOrWhiteSpace(fanartUrl))
                {
                    var nfoPath = Path.Combine(outputFolder, safeName + ".nfo");
                    File.WriteAllText(nfoPath, BuildNfo(title, posterUrl, fanartUrl), Encoding.UTF8);
                }

                written++;
                progress?.Report((double)i / (rows.Count - 1) * 100.0);
            }

            _logger.Info($"CsvStrmLoader: Wrote {written} item(s) to {outputFolder}");
        }

        private static string BuildNfo(string title, string posterUrl, string fanartUrl)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>");
            sb.AppendLine("<movie>");
            sb.AppendLine($"  <title>{SecurityElement.Escape(title)}</title>");

            if (!string.IsNullOrWhiteSpace(posterUrl) || !string.IsNullOrWhiteSpace(fanartUrl))
            {
                sb.AppendLine("  <art>");
                if (!string.IsNullOrWhiteSpace(posterUrl))
                {
                    sb.AppendLine($"    <poster>{SecurityElement.Escape(posterUrl)}</poster>");
                }
                if (!string.IsNullOrWhiteSpace(fanartUrl))
                {
                    sb.AppendLine($"    <fanart>{SecurityElement.Escape(fanartUrl)}</fanart>");
                }
                sb.AppendLine("  </art>");
            }

            sb.AppendLine("</movie>");
            return sb.ToString();
        }

        private static int FindColumnIndex(List<string> headers, params string[] candidates)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                var h = (headers[i] ?? string.Empty).Trim().TrimStart('\uFEFF').ToLowerInvariant();
                foreach (var c in candidates)
                {
                    if (h == c)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        private static string GetColumn(List<string> row, int index)
        {
            return (index >= 0 && index < row.Count) ? row[index] : null;
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var ch in name)
            {
                sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            }
            return sb.ToString().Trim();
        }

        private static List<List<string>> ParseCsv(string text)
        {
            var rows = new List<List<string>>();
            var currentRow = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == ',')
                    {
                        currentRow.Add(field.ToString());
                        field.Clear();
                    }
                    else if (c == '\r')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '\n')
                        {
                            i++;
                        }
                        currentRow.Add(field.ToString());
                        field.Clear();
                        rows.Add(currentRow);
                        currentRow = new List<string>();
                    }
                    else if (c == '\n')
                    {
                        currentRow.Add(field.ToString());
                        field.Clear();
                        rows.Add(currentRow);
                        currentRow = new List<string>();
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
            }

            if (field.Length > 0 || currentRow.Count > 0)
            {
                currentRow.Add(field.ToString());
                rows.Add(currentRow);
            }

            return rows;
        }
    }
}

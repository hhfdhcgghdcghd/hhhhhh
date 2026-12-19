using MediaBrowser.Model.Plugins;

namespace CsvStrmLoader.Configuration
{
    public class PluginConfiguration : BasePluginConfiguration
    {
        public string CsvUrl { get; set; } =
            "https://docs.google.com/spreadsheets/d/e/2PACX-1vQ5FVT7Kb9AtBvhke3lZdaoQOpcfQXSwTTXujxYjyYlLT9Kyb1NozTvyEOATaIULkiCK0vFgLpGiTth/pub?gid=1971947815&single=true&output=csv";

        public string OutputFolder { get; set; } = "/storage/emulated/0/STRM_Movies";
    }
}

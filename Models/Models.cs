using System.ComponentModel;

namespace TS_to_MP4.Models
{
    // Represents the application configuration state.
    public class AppSettings
    {
        public string Theme { get; set; } = "Light";
    }

    // Represents a single log entry for the conversion process.
    public class LogInfo : INotifyPropertyChanged
    {
        private string _action;
        private string _status;

        public string Action
        {
            get => _action;
            set { if (_action == value) return; _action = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Action))); }
        }
        public string Prefix { get; set; }
        public string Src    { get; set; }
        public string Dest   { get; set; }

        public string Status
        {
            get => _status;
            set
            {
                if (_status == value) return;
                _status = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusBase)));
            }
        }

        // Clean status string without progress suffix — used by XAML DataTriggers for color matching.
        public string StatusBase => _status?.StartsWith("CONVERTING") == true ? "CONVERTING..." : _status;

        public event PropertyChangedEventHandler PropertyChanged;
    }

    // Tracks the statistical summary of a batch process.
    public class SummaryStats
    {
        public int Total   { get; set; }
        public int Success { get; set; }
        public int Fail    { get; set; }
        public int Skipped { get; set; }
    }
}

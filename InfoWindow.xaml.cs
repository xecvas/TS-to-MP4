using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TS_to_MP4.Utilities;

namespace TS_to_MP4
{
    public enum InfoType { Info, Success, Error }

    public partial class InfoWindow : Window
    {
        public InfoWindow(bool isDarkMode, string title, string message, InfoType type = InfoType.Info)
        {
            InitializeComponent();
            ThemeHelper.ApplyTheme(this.Resources, isDarkMode, false);

            txtTitle.Text   = title;
            txtMessage.Text = message;

            // Icon and accent color per type.
            string icon; Color accent;
            switch (type)
            {
                case InfoType.Success: icon = "✔"; accent = Color.FromRgb(0x19, 0x87, 0x54); break;
                case InfoType.Error:   icon = "✖"; accent = Color.FromRgb(0xDC, 0x35, 0x45); break;
                default:               icon = "ℹ"; accent = Color.FromRgb(0x0D, 0x6E, 0xFD); break;
            }

            var brush        = new SolidColorBrush(accent);
            txtIcon.Text     = icon;
            txtIcon.Foreground = brush;
            btnOk.Background = brush;
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();
        private void btnOk_Click(object sender, RoutedEventArgs e) => Close();
    }
}

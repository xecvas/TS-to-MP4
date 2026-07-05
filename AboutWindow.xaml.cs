using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;
using TS_to_MP4.Utilities;

namespace TS_to_MP4
{
    public partial class AboutWindow : Window
    {
        public AboutWindow(bool isDarkMode)
        {
            InitializeComponent();
            ThemeHelper.ApplyTheme(this.Resources, isDarkMode, false);
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => DragMove();

        private void btnOk_Click(object sender, RoutedEventArgs e) => Close();

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
    }
}

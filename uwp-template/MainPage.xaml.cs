using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace LumiaApp
{
    public sealed partial class MainPage : Page
    {
        public MainPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            MetroAudio.PlayStartupChime();
        }

        private void OnTestClick(object sender, RoutedEventArgs e)
        {
            MetroAudio.PlaySuccess();
            StatusText.Text = "Running in Metro UI + Segoe with procedural audio cues!";
        }
    }
}

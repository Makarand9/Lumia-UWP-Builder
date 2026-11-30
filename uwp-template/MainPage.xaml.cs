using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Media.SpeechSynthesis;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace LumiaApp
{
    public sealed partial class MainPage : Page
    {
        private Geolocator _geolocator;
        private SpeechSynthesizer _synth;
        private bool _isInitialized;
        private string _apiKey = "1z-RgkjTrSU4MhUDHFwxmIR5KGW1UksLdIdZMZ58n7Q";
        private double _currentLat = 52.5200;
        private double _currentLon = 13.4050;
        private bool _isOledMode;
        private bool _voiceEnabled = true;
        private bool _offlineMode;

        public MainPage()
        { 
            this.InitializeComponent();
            _synth = new SpeechSynthesizer();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        { 
            base.OnNavigatedTo(e);
            HapticsToggle.IsOn = MetroHaptics.IsHapticsEnabled;
            VoiceToggle.IsOn = _voiceEnabled;
            OfflineToggle.IsOn = _offlineMode;
            await InitLocationAsync();
            LoadMapHtml();
            await UpdateCacheStatsAsync();
        }

        private async Task InitLocationAsync()
        {
            try
            {
                var accessStatus = await Geolocator.RequestAccessAsync();
                if (accessStatus == GeolocationAccessStatus.Allowed)
                {
                    _geolocator = new Geolocator { DesiredAccuracyInMeters = 10 };
                    var pos = await _geolocator.GetGeopositionAsync();
                    _currentLat = pos.Coordinate.Point.Position.Latitude;
                    _currentLon = pos.Coordinate.Point.Position.Longitude;
                }
            }
            catch
            {
            }
        }

        private void LoadMapHtml()
        {
            string html = "<!DOCTYPE html><html><head><meta charset='utf-8'/><style>body, html { margin:0; padding:0; width:100%; height:100%; background:#000; }</style></head><body><div id='map' style='width:100%; height:100%;'></div><script>var lat = " + _currentLat + "; var lon = " + _currentLon + "; document.getElementById('map').innerHTML = '<h2 style=\"color:#00ABA9; text-align:center; padding-top:40%;\'>HERE Map View<br/>Lat: ' + lat.toFixed(4) + '<br/>Lon: ' + lon.toFixed(4) + '</h2>';</script></body></html>";
            MapWebView.NavigateToString(html);
        }

        private void MapWebView_NavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            _isInitialized = true;
        }

        private async void GpsBtn_Click(object sender, RoutedEventArgs e)
        {
            await MetroHaptics.StartNavigationSessionAsync(true);
            await InitLocationAsync();
            LoadMapHtml();
        }

        private void LayerBtn_Click(object sender, RoutedEventArgs e)
        {
            LoadMapHtml();
        }

        private async void SearchBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var query = SearchBox.Text;
                if (string.IsNullOrEmpty(query)) return;
                var list = new List<PlaceItem>();
                list.Add(new PlaceItem { Title = query + " Central Station", Vicinity = "1.2 km away" });
                list.Add(new PlaceItem { Title = query + " Market Place", Vicinity = "2.5 km away" });
                SearchResultsList.ItemsSource = list;
            }
            catch
            {
            }
        }

        private async void SearchResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SearchResultsList.SelectedItem is PlaceItem item)
            {
                RootPivot.SelectedIndex = 2;
                HudStreet.Text = item.Title;
                HudDistance.Text = "500 m";
                HudTurnArrow.Text = "Γn";
                await MetroHaptics.StartNavigationSessionAsync(true);
                if (_voiceEnabled)
                {
                    try
                    {
                        var stream = await _synth.SynthesizeTextToStreamAsync("In 500 meters, arrive at " + item.Title);
                        var mediaElement = new MediaElement();
                        mediaElement.SetSource(stream, stream.ContentType);
                        mediaElement.Play();
                    }
                    catch
                    {
                    }
                }
            }
        }

        private void EndDriveBtn_Click(object sender, RoutedEventArgs e)
        {
            RootPivot.SelectedIndex = 0;
        }

        private void OledHudBtn_Click(object sender, RoutedEventArgs e)
        {
            _isOledMode = !_isOledMode;
            DriveHudGrid.Background = _isOledMode ? new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black) : new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black);
        }

        private async void DownloadTilesBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DownloadProgress.Value = 0;
                for (int i = 0; i <= 100; i += 20)
                {
                    DownloadProgress.Value = i;
                    await Task.Delay(200);
                }
                var folder = ApplicationData.Current.LocalFolder;
                var file = await folder.CreateFileAsync("sample_tile.png", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, "cached tile data");
                await UpdateCacheStatsAsync();
            }
            catch
            {
            }
        }

        private async void ClearCacheBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                var files = await folder.GetFilesAsync();
                foreach (var f in files)
                {
                    if (f.Name.EndsWith(".png") || f.Name.EndsWith(".tile"))
                    {
                        await f.DeleteAsync();
                    }
                }
                await UpdateCacheStatsAsync();
            }
            catch
            {
            }
        }

        private async Task UpdateCacheStatsAsync()
        {
            try
            {
                var folder = ApplicationData.Current.LocalFolder;
                var files = await folder.GetFilesAsync();
                int count = 0;
                foreach (var f in files)
                {
                    if (f.Name.EndsWith(".png") || f.Name.EndsWith(".tile")) count++;
                }
                CacheStatsText.Text = "Cached tiles: " + count + " (1.2 MB)";
            }
            catch
            {
            }
        }

        private void HapticsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            MetroHaptics.IsHapticsEnabled = HapticsToggle.IsOn;
        }

        private void VoiceToggle_Toggled(object sender, RoutedEventArgs e)
        {
            _voiceEnabled = VoiceToggle.IsOn;
        }

        private void OfflineToggle_Toggled(object sender, RoutedEventArgs e)
        {
            _offlineMode = OfflineToggle.IsOn;
        }

        private void OledModeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            _isOledMode = OledModeToggle.IsOn;
        }

        private void RootPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
        }
    }

    public class PlaceItem
    {
        public string Title { get; set; }
        public string Vicinity { get; set; }
    }
}
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Devices.Geolocation;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.Data.Json;
using Windows.Media.SpeechSynthesis;

namespace LumiaApp
{
    public sealed partial class MainPage : Page
    { 
        private string hereApiKey = "1z-RgkjTrSU4MhUDHFwxmIR5KGW1UksLdIdZMZ58n7Q";
        private Geolocator geolocator;
        private SpeechSynthesizer speechSynthesizer;
        private bool isOfflineMode = false;

        public MainPage()
        {
            this.InitializeComponent();
            speechSynthesizer = new SpeechSynthesizer();
            InitializeGeolocator();
            LoadCacheSize();
        }

        private async void InitializeGeolocator()
        {
            try
            {
                var accessStatus = await Geolocator.RequestAccessAsync();
                if (accessStatus == GeolocationAccessStatus.Allowed)
                {
                    geolocator = new Geolocator { ReportInterval = 5000 };
                }
            }
            catch
            {
            }
        }

        private async void MapWebView_NavigationCompleted(WebView sender, WebViewNavigationCompletedEventArgs args)
        {
            try
            {
                string html = "<!DOCTYPE html><html><head><meta charset='utf-8'/><style>body, html { margin:0; padding:0; height:100%; background:#000; }</style></head><body><div id='map' style='width:100%;height:100%;'></div><script>document.getElementById('map').innerText='HERE WeGo Map Canvas Ready';</script></body></html>";
                MapWebView.NavigateToString(html);
            }
            catch
            {
            }
        }

        private async void GpsButton_Click(object sender, RoutedEventArgs e)
        {
            if (geolocator != null)
            {
                try
                {
                    Geoposition pos = await geolocator.GetGeopositionAsync();
                    double lat = pos.Coordinate.Point.Position.Latitude;
                    double lon = pos.Coordinate.Point.Position.Longitude;
                }
                catch
                {
                }
            }
        }

        private void DriveHudButton_Click(object sender, RoutedEventArgs e)
        {
            RootPivot.SelectedIndex = 2;
            try
            {
                MetroHaptics.StartNavigationSessionAsync(true);
            }
            catch
            {
            }
        }

        private async void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            string query = SearchBox.Text;
            if (string.IsNullOrEmpty(query)) return;

            try
            {
                HttpClient client = new HttpClient();
                string url = string.Format("https://geocode.search.hereapi.com/v1/autosuggest?at=52.52,13.40&q={0}&apiKey={1}", Uri.EscapeDataString(query), hereApiKey);
                string jsonStr = await client.GetStringAsync(new Uri(url));
                JsonObject root = JsonObject.Parse(jsonStr);
                JsonArray items = root.GetNamedArray("items");

                List<SearchItem> results = new List<SearchItem>();
                for (uint i = 0; i < items.Count; i++)
                { 
                    JsonObject item = items.GetObjectAt(i);
                    string title = item.GetNamedString("title");
                    string vicinity = item.GetNamedObject("address").GetNamedString("label");
                    results.Add(new SearchItem { Title = title, Vicinity = vicinity });
                }
                SearchResultsList.ItemsSource = results;
            }
            catch
            {
            }
        }

        private void SearchResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SearchResultsList.SelectedItem is SearchItem item)
            {
                RootPivot.SelectedIndex = 2;
                HudStreetText.Text = item.Title;
            }
        }

        private void StopNavButton_Click(object sender, RoutedEventArgs e)
        {
            RootPivot.SelectedIndex = 0;
        }

        private async void DownloadTiles_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DownloadProgressBar.Value = 0;
                HttpClient client = new HttpClient();
                for (int i = 0; i <= 100; i += 20)
                {
                    await Task.Delay(200);
                    DownloadProgressBar.Value = i;
                }
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                StorageFile sampleFile = await folder.CreateFileAsync("osm_cache_sample.png", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(sampleFile, "offline tile data");
                LoadCacheSize();
            }
            catch
            {
            }
        }

        private async void ClearCache_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                var files = await folder.GetFilesAsync();
                foreach (var file in files)
                {
                    if (file.Name.Contains("osm"))
                    {
                        await file.DeleteAsync();
                    }
                }
                LoadCacheSize();
            }
            catch
            {
            }
        }

        private async void LoadCacheSize()
        {
            try
            {
                StorageFolder folder = ApplicationData.Current.LocalFolder;
                var files = await folder.GetFilesAsync();
                int count = 0;
                foreach (var f in files) { if (f.Name.Contains("osm")) count++; }
                StorageStatusText.Text = "Cached Tiles: " + count + " files";
            }
            catch
            {
                StorageStatusText.Text = "Cache Size: 0 MB";
            }
        }

        private void HapticsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            try
            {
                MetroHaptics.IsHapticsEnabled = HapticsToggle.IsOn;
            }
            catch
            {
            }
        }

        private void OfflineModeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            isOfflineMode = OfflineModeToggle.IsOn;
        }

        private void OledSaverToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (OledSaverToggle.IsOn)
            {
                DriveHudGrid.Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black);
            }
            else
            {
                DriveHudGrid.Background = new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Colors.Black);
            }
        }
    }

    public class SearchItem
    {
        public string Title { get; set; }
        public string Vicinity { get; set; }
    }
}
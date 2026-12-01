using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Devices.Geolocation;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;

namespace LumiaApp
{
    public class SearchResultItem
    {
        public string Title { get; set; }
        public string Address { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public string DistanceLabel { get; set; }
    }

    public class ManeuverItem
    {
        public string Instruction { get; set; }
        public string Meta { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public int LengthMeters { get; set; }
        public bool Alerted200 { get; set; }
        public bool Alerted50 { get; set; }
    }

    public sealed partial class MainPage : Page
    {
        private const int TileSize = 256;
        private readonly HttpClient _http = new HttpClient();
        private readonly Dictionary<string, Image> _tileImages = new Dictionary<string, Image>();

        private Geolocator _geolocator;
        private CancellationTokenSource _osmCts;

        private double _centerLat = 19.8762;
        private double _centerLon = 75.3433;
        private double _gpsLat = 19.8762;
        private double _gpsLon = 75.3433;
        private bool _hasGps = false;
        private int _zoom = 14;

        private string _layerStyle = "explore.day";
        private string _transportMode = "car";
        private bool _followGps = true;
        private bool _voiceEnabled = true;
        private bool _forceOffline = false;
        private bool _isNavigating = false;

        private double _destLat = 0;
        private double _destLon = 0;
        private bool _hasDest = false;
        private List<Point> _routeLatLon = new List<Point>();
        private List<ManeuverItem> _maneuvers = new List<ManeuverItem>();
        private int _currentManeuverIndex = 0;
        private DateTime _lastRenderTime = DateTime.MinValue;

        public MainPage()
        {
            this.InitializeComponent();
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("LumiaHereMapsUWP/1.0 (Windows10Mobile)");
            this.Loaded += MainPage_Loaded;
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            LoadSettings();
            MetroAudio.PlayStartupChime();
            RenderMap();
            await UpdateOsmStorageCountAsync();
            await InitGpsAsync();
        }

        private void LoadSettings()
        {
            var ls = ApplicationData.Current.LocalSettings.Values;
            if (ls.ContainsKey("HereApiKey")) TxtHereApiKey.Text = ls["HereApiKey"] as string ?? "";
            if (ls.ContainsKey("Haptics")) MetroHaptics.IsHapticsEnabled = (bool)ls["Haptics"];
            if (ls.ContainsKey("Voice")) _voiceEnabled = (bool)ls["Voice"];
            if (ls.ContainsKey("Offline")) _forceOffline = (bool)ls["Offline"];

            ToggleHaptics.IsOn = MetroHaptics.IsHapticsEnabled;
            ToggleVoice.IsOn = _voiceEnabled;
            ToggleOffline.IsOn = _forceOffline;
            MetroAudio.IsMuted = !_voiceEnabled;
        }

        private string GetHereApiKey()
        {
            return (TxtHereApiKey.Text ?? "").Trim();
        }

        private async Task InitGpsAsync()
        {
            try
            {
                var access = await Geolocator.RequestAccessAsync();
                if (access != GeolocationAccessStatus.Allowed)
                {
                    TxtMapStatus.Text = "GPS permission denied (enable Location in Settings)";
                    return;
                }
                _geolocator = new Geolocator { DesiredAccuracy = PositionAccuracy.High, MovementThreshold = 5 };
                _geolocator.PositionChanged += Geolocator_PositionChanged;
                var pos = await _geolocator.GetGeopositionAsync();
                UpdateGpsPosition(pos.Coordinate);
            }
            catch
            {
                TxtMapStatus.Text = "Waiting for GPS signal...";
            }
        }

        private async void Geolocator_PositionChanged(Geolocator sender, PositionChangedEventArgs args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                UpdateGpsPosition(args.Position.Coordinate);
            });
        }

        private void UpdateGpsPosition(Geocoordinate coord)
        {
            _gpsLat = coord.Point.Position.Latitude;
            _gpsLon = coord.Point.Position.Longitude;
            _hasGps = true;

            if (_followGps)
            {
                _centerLat = _gpsLat;
                _centerLon = _gpsLon;
            }

            double speedKmh = coord.Speed.HasValue && !double.IsNaN(coord.Speed.Value)
                ? coord.Speed.Value * 3.6
                : 0.0;

            TxtMapStatus.Text = _forceOffline ? "Offline OSM Mode" : "HERE Maps Ready";
            RenderMap();

            if (_isNavigating && _maneuvers.Count > 0)
            {
                UpdateActiveNavigation(speedKmh);
            }
        }

        // ======================== SLIPPY TILE MAP ========================
        private void MapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RenderMap();
        }

        private void MapCanvas_ManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e)
        {
            _followGps = false;
            BtnFollowGps.Content = "gps: off";
            BtnFollowGps.Foreground = new SolidColorBrush(Windows.UI.Colors.White);

            double worldSize = TileSize * Math.Pow(2, _zoom);
            double cx = LonToPixelX(_centerLon, _zoom) - e.Delta.Translation.X;
            double cy = LatToPixelY(_centerLat, _zoom) - e.Delta.Translation.Y;
            cx = Math.Max(0, Math.Min(worldSize, cx));
            cy = Math.Max(0, Math.Min(worldSize, cy));

            _centerLon = PixelXToLon(cx, _zoom);
            _centerLat = PixelYToLat(cy, _zoom);

            if ((DateTime.UtcNow - _lastRenderTime).TotalMilliseconds > 80)
            {
                RenderMap();
            }
        }

        private void MapCanvas_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
        {
            RenderMap();
        }

        private async void RenderMap()
        {
            _lastRenderTime = DateTime.UtcNow;
            double w = MapCanvas.ActualWidth;
            double h = MapCanvas.ActualHeight;
            if (w <= 0 || h <= 0) return;

            TxtMapCoords.Text = string.Format("Zoom {0} | {1:F4}, {2:F4}", _zoom, _centerLat, _centerLon);
            TxtOsmTarget.Text = string.Format("Center: {0:F4}, {1:F4} (Zoom 11-14, ~3 km)", _centerLat, _centerLon);

            double centerPxX = LonToPixelX(_centerLon, _zoom);
            double centerPxY = LatToPixelY(_centerLat, _zoom);
            double topLeftX = centerPxX - w / 2.0;
            double topLeftY = centerPxY - h / 2.0;

            int maxTile = (1 << _zoom) - 1;
            int minTx = Math.Max(0, (int)Math.Floor(topLeftX / TileSize));
            int maxTx = Math.Min(maxTile, (int)Math.Floor((topLeftX + w) / TileSize));
            int minTy = Math.Max(0, (int)Math.Floor(topLeftY / TileSize));
            int maxTy = Math.Min(maxTile, (int)Math.Floor((topLeftY + h) / TileSize));

            var neededKeys = new HashSet<string>();
            for (int tx = minTx; tx <= maxTx; tx++)
            {
                for (int ty = minTy; ty <= maxTy; ty++)
                {
                    string key = _zoom + "_" + tx + "_" + ty + "_" + (_forceOffline ? "osm" : _layerStyle);
                    neededKeys.Add(key);

                    Image img;
                    if (!_tileImages.TryGetValue(key, out img))
                    {
                        img = new Image { Width = TileSize, Height = TileSize, Stretch = Stretch.Fill };
                        _tileImages[key] = img;
                        TileLayer.Children.Add(img);
                        var _ = LoadTileImageAsync(img, _zoom, tx, ty);
                    }

                    Canvas.SetLeft(img, tx * TileSize - topLeftX);
                    Canvas.SetTop(img, ty * TileSize - topLeftY);
                }
            }

            // Prune offscreen tiles
            var toRemove = new List<string>();
            foreach (var kv in _tileImages)
            {
                if (!neededKeys.Contains(kv.Key))
                {
                    TileLayer.Children.Remove(kv.Value);
                    toRemove.Add(kv.Key);
                }
            }
            foreach (var k in toRemove) _tileImages.Remove(k);

            // GPS Dot
            if (_hasGps)
            {
                double gx = LonToPixelX(_gpsLon, _zoom) - topLeftX;
                double gy = LatToPixelY(_gpsLat, _zoom) - topLeftY;
                Canvas.SetLeft(GpsOuterDot, gx - 11);
                Canvas.SetTop(GpsOuterDot, gy - 11);
                Canvas.SetLeft(GpsInnerDot, gx - 6);
                Canvas.SetTop(GpsInnerDot, gy - 6);
                GpsOuterDot.Visibility = Visibility.Visible;
                GpsInnerDot.Visibility = Visibility.Visible;
            }

            // Destination Pin
            if (_hasDest)
            {
                double dx = LonToPixelX(_destLon, _zoom) - topLeftX;
                double dy = LatToPixelY(_destLat, _zoom) - topLeftY;
                Canvas.SetLeft(DestDot, dx - 8);
                Canvas.SetTop(DestDot, dy - 8);
                DestDot.Visibility = Visibility.Visible;
            }

            // Route Polyline
            if (_routeLatLon.Count > 1)
            {
                var pts = new PointCollection();
                foreach (var p in _routeLatLon)
                {
                    pts.Add(new Point(LonToPixelX(p.Y, _zoom) - topLeftX, LatToPixelY(p.X, _zoom) - topLeftY));
                }
                RoutePolyline.Points = pts;
            }
            else
            {
                RoutePolyline.Points = new PointCollection();
            }
        }

        private async Task LoadTileImageAsync(Image img, int z, int x, int y)
        {
            // 1. Try cached local OSM tile first if offline or present
            try
            {
                string fileName = string.Format("osm_{0}_{1}_{2}.png", z, x, y);
                var item = await ApplicationData.Current.LocalFolder.TryGetItemAsync(fileName);
                if (item is StorageFile file)
                {
                    using (var stream = await file.OpenReadAsync())
                    {
                        var bmp = new BitmapImage();
                        await bmp.SetSourceAsync(stream);
                        img.Source = bmp;
                        if (_forceOffline) return;
                    }
                }
            }
            catch { }

            if (_forceOffline) return;

            // 2. Load HERE Raster Tile v3 if API key exists, else live OSM tile
            string apiKey = GetHereApiKey();
            string url = !string.IsNullOrEmpty(apiKey)
                ? string.Format("https://maps.hereapi.com/v3/base/mc/{0}/{1}/{2}/png8?style={3}&size=256&apiKey={4}", z, x, y, _layerStyle, Uri.EscapeDataString(apiKey))
                : string.Format("https://tile.openstreetmap.org/{0}/{1}/{2}.png", z, x, y);

            try
            {
                img.Source = new BitmapImage(new Uri(url));
            }
            catch { }
        }

        private void BtnMapLayer_Click(object sender, RoutedEventArgs e)
        {
            MetroAudio.PlayTap();
            if (_layerStyle == "explore.day") { _layerStyle = "explore.night"; BtnMapLayer.Content = "night"; }
            else if (_layerStyle == "explore.night") { _layerStyle = "satellite.day"; BtnMapLayer.Content = "satellite"; }
            else { _layerStyle = "explore.day"; BtnMapLayer.Content = "day"; }
            RenderMap();
        }

        private void BtnFollowGps_Click(object sender, RoutedEventArgs e)
        {
            MetroAudio.PlayTap();
            _followGps = !_followGps;
            BtnFollowGps.Content = _followGps ? "gps: on" : "gps: off";
            BtnFollowGps.Foreground = new SolidColorBrush(_followGps
                ? Windows.UI.Color.FromArgb(255, 0, 171, 169)
                : Windows.UI.Colors.White);
            if (_followGps && _hasGps)
            {
                _centerLat = _gpsLat;
                _centerLon = _gpsLon;
            }
            RenderMap();
        }

        private void BtnZoomIn_Click(object sender, RoutedEventArgs e)
        {
            MetroAudio.PlayTap();
            if (_zoom < 18) { _zoom++; RenderMap(); }
        }

        private void BtnZoomOut_Click(object sender, RoutedEventArgs e)
        {
            MetroAudio.PlayTap();
            if (_zoom > 3) { _zoom--; RenderMap(); }
        }

        // ======================== HERE SEARCH & ROUTING ========================
        private void BtnModeCar_Click(object sender, RoutedEventArgs e) { SetTransportMode("car"); }
        private void BtnModeWalk_Click(object sender, RoutedEventArgs e) { SetTransportMode("pedestrian"); }
        private void BtnModeBike_Click(object sender, RoutedEventArgs e) { SetTransportMode("bicycle"); }

        private void SetTransportMode(string mode)
        {
            MetroAudio.PlayTap();
            _transportMode = mode;
            BtnModeCar.Background = new SolidColorBrush(mode == "car" ? Windows.UI.Color.FromArgb(255, 0, 171, 169) : Windows.UI.Color.FromArgb(255, 26, 26, 26));
            BtnModeCar.Foreground = new SolidColorBrush(mode == "car" ? Windows.UI.Colors.Black : Windows.UI.Colors.White);
            BtnModeWalk.Background = new SolidColorBrush(mode == "pedestrian" ? Windows.UI.Color.FromArgb(255, 0, 171, 169) : Windows.UI.Color.FromArgb(255, 26, 26, 26));
            BtnModeWalk.Foreground = new SolidColorBrush(mode == "pedestrian" ? Windows.UI.Colors.Black : Windows.UI.Colors.White);
            BtnModeBike.Background = new SolidColorBrush(mode == "bicycle" ? Windows.UI.Color.FromArgb(255, 0, 171, 169) : Windows.UI.Color.FromArgb(255, 26, 26, 26));
            BtnModeBike.Foreground = new SolidColorBrush(mode == "bicycle" ? Windows.UI.Colors.Black : Windows.UI.Colors.White);
        }

        private async void BtnSearchGo_Click(object sender, RoutedEventArgs e)
        {
            string query = (TxtSearchBox.Text ?? "").Trim();
            string apiKey = GetHereApiKey();
            if (string.IsNullOrEmpty(query)) return;
            if (string.IsNullOrEmpty(apiKey))
            {
                TxtMapStatus.Text = "Add your HERE API Key in Settings first";
                MainPivot.SelectedIndex = 4;
                return;
            }

            MetroAudio.PlayTap();
            try
            {
                string url = string.Format(
                    "https://discover.search.hereapi.com/v1/discover?q={0}&at={1},{2}&limit=12&apiKey={3}",
                    Uri.EscapeDataString(query), _centerLat, _centerLon, Uri.EscapeDataString(apiKey));
                string json = await _http.GetStringAsync(url);
                var root = JsonObject.Parse(json);
                var items = root.GetNamedArray("items");
                var results = new List<SearchResultItem>();

                for (uint i = 0; i < items.Count; i++)
                {
                    var obj = items.GetObjectAt(i);
                    string title = obj.GetNamedString("title", "Place");
                    string addr = obj.ContainsKey("address") ? obj.GetNamedObject("address").GetNamedString("label", "") : "";
                    var pos = obj.GetNamedObject("position");
                    double lat = pos.GetNamedNumber("lat");
                    double lon = pos.GetNamedNumber("lng");
                    double distKm = HaversineMeters(_gpsLat, _gpsLon, lat, lon) / 1000.0;
                    results.Add(new SearchResultItem
                    {
                        Title = title,
                        Address = addr,
                        Lat = lat,
                        Lon = lon,
                        DistanceLabel = string.Format("{0:F1} km away — Tap to route", distKm)
                    });
                }
                ListSearchResults.ItemsSource = results;
            }
            catch (Exception ex)
            {
                ListSearchResults.ItemsSource = new List<SearchResultItem>
                {
                    new SearchResultItem { Title = "Search failed", Address = ex.Message, DistanceLabel = "Check internet & HERE API key" }
                };
            }
        }

        private async void ListSearchResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = ListSearchResults.SelectedItem as SearchResultItem;
            if (item == null || (item.Lat == 0 && item.Lon == 0)) return;
            ListSearchResults.SelectedItem = null;

            _destLat = item.Lat;
            _destLon = item.Lon;
            _hasDest = true;

            await CalculateHereRouteAsync();
            MainPivot.SelectedIndex = 2; // Switch to Drive+
        }

        private async Task CalculateHereRouteAsync()
        {
            string apiKey = GetHereApiKey();
            if (string.IsNullOrEmpty(apiKey) || !_hasDest) return;

            try
            {
                string url = string.Format(
                    "https://router.hereapi.com/v8/routes?transportMode={0}&origin={1},{2}&destination={3},{4}&return=polyline,summary,actions,instructions&apiKey={5}",
                    _transportMode, _gpsLat, _gpsLon, _destLat, _destLon, Uri.EscapeDataString(apiKey));

                string json = await _http.GetStringAsync(url);
                var root = JsonObject.Parse(json);
                var routes = root.GetNamedArray("routes");
                if (routes.Count == 0) return;

                var section = routes.GetObjectAt(0).GetNamedArray("sections").GetObjectAt(0);
                string poly = section.GetNamedString("polyline");
                _routeLatLon = DecodeFlexiblePolyline(poly);

                var summary = section.GetNamedObject("summary");
                int totalSec = (int)summary.GetNamedNumber("duration", 0);
                int totalMeters = (int)summary.GetNamedNumber("length", 0);

                var actions = section.GetNamedArray("actions");
                _maneuvers.Clear();
                for (uint i = 0; i < actions.Count; i++)
                {
                    var act = actions.GetObjectAt(i);
                    string instr = act.GetNamedString("instruction", "Continue");
                    int len = act.ContainsKey("length") ? (int)act.GetNamedNumber("length", 0) : 0;
                    int offset = act.ContainsKey("offset") ? (int)act.GetNamedNumber("offset", 0) : 0;
                    Point pt = (offset >= 0 && offset < _routeLatLon.Count) ? _routeLatLon[offset] : new Point(_destLat, _destLon);

                    _maneuvers.Add(new ManeuverItem
                    {
                        Instruction = instr,
                        LengthMeters = len,
                        Meta = FormatDistance(len),
                        Lat = pt.X,
                        Lon = pt.Y
                    });
                }

                _currentManeuverIndex = 0;
                ListManeuvers.ItemsSource = null;
                ListManeuvers.ItemsSource = _maneuvers;

                string etaText = string.Format("ETA: {0} min ({1})", Math.Max(1, totalSec / 60), FormatDistance(totalMeters));
                TxtDriveEta.Text = etaText;
                TxtOledMeta.Text = etaText + "   |   0 km/h";

                if (_maneuvers.Count > 0)
                {
                    TxtDriveDist.Text = FormatDistance(_maneuvers[0].LengthMeters);
                    TxtDriveInstruction.Text = _maneuvers[0].Instruction;
                    TxtOledDist.Text = TxtDriveDist.Text;
                    TxtOledInstruction.Text = _maneuvers[0].Instruction;
                }

                MetroAudio.PlaySuccess();
                RenderMap();
            }
            catch (Exception ex)
            {
                TxtDriveInstruction.Text = "Route error: " + ex.Message;
            }
        }

        // ======================== DRIVE+ NAVIGATION & HAPTICS ========================
        private async void BtnStartNav_Click(object sender, RoutedEventArgs e)
        {
            if (_maneuvers.Count == 0)
            {
                TxtDriveInstruction.Text = "Search and select a destination first.";
                return;
            }
            _isNavigating = true;
            _followGps = true;
            BtnFollowGps.Content = "gps: on";
            await MetroHaptics.StartNavigationSessionAsync(true);
            MetroAudio.PlaySuccess();
            if (ToggleOledDefault.IsOn) OledOverlay.Visibility = Visibility.Visible;
            if (_voiceEnabled)
            {
                var _ = MetroAudio.SpeakAsync("Navigation started. " + _maneuvers[0].Instruction);
            }
        }

        private void BtnStopNav_Click(object sender, RoutedEventArgs e)
        {
            _isNavigating = false;
            OledOverlay.Visibility = Visibility.Collapsed;
            MetroHaptics.StopNavigationSession();
            MetroAudio.PlayTap();
        }

        private void BtnOledToggle_Click(object sender, RoutedEventArgs e)
        {
            MetroAudio.PlayTap();
            OledOverlay.Visibility = OledOverlay.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateActiveNavigation(double speedKmh)
        {
            if (_currentManeuverIndex >= _maneuvers.Count) return;
            var step = _maneuvers[_currentManeuverIndex];
            double dist = HaversineMeters(_gpsLat, _gpsLon, step.Lat, step.Lon);

            TxtDriveDist.Text = FormatDistance((int)dist);
            TxtDriveInstruction.Text = step.Instruction;
            TxtDriveSpeed.Text = string.Format("{0:F0} km/h", speedKmh);

            TxtOledDist.Text = TxtDriveDist.Text;
            TxtOledInstruction.Text = step.Instruction;
            TxtOledMeta.Text = string.Format("{0}   |   {1:F0} km/h", TxtDriveEta.Text, speedKmh);

            if (dist <= 200 && dist > 65 && !step.Alerted200)
            {
                step.Alerted200 = true;
                MetroHaptics.TriggerTurnHeadsUp200m("In 200 meters, " + step.Instruction, _voiceEnabled);
            }
            else if (dist <= 50 && !step.Alerted50)
            {
                step.Alerted50 = true;
                MetroHaptics.TriggerTurnImminent50m(step.Instruction, _voiceEnabled);
                if (_currentManeuverIndex + 1 < _maneuvers.Count) _currentManeuverIndex++;
            }
        }
         // ======================== OSM OFFLINE DOWNLOADER ========================
        private async void BtnOsmDownload_Click(object sender, RoutedEventArgs e)
        {
            if (_osmCts != null) return;
            _osmCts = new CancellationTokenSource();
            var ct = _osmCts.Token;

            var tileCoords = new List<Tuple<int, int, int>>();
            double delta = 0.025; // ~3 km radius
            for (int z = 11; z <= 14; z++)
            {
                int x1 = LonToTileX(_centerLon - delta, z);
                int x2 = LonToTileX(_centerLon + delta, z);
                int y1 = LatToTileY(_centerLat + delta, z);
                int y2 = LatToTileY(_centerLat - delta, z);
                for (int x = Math.Min(x1, x2); x <= Math.Max(x1, x2); x++)
                    for (int y = Math.Min(y1, y2); y <= Math.Max(y1, y2); y++)
                        tileCoords.Add(Tuple.Create(z, x, y));
            }

            OsmProgressBar.Value = 0;
            int done = 0;
            int total = tileCoords.Count;
            TxtOsmProgress.Text = string.Format("Downloading 0 / {0} tiles...", total);

            try
            {
                foreach (var t in tileCoords)
                {
                    if (ct.IsCancellationRequested) break;
                    string fname = string.Format("osm_{0}_{1}_{2}.png", t.Item1, t.Item2, t.Item3);
                    if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(fname) == null)
                    {
                        string url = string.Format("https://tile.openstreetmap.org/{0}/{1}/{2}.png", t.Item1, t.Item2, t.Item3);
                        byte[] bytes = await _http.GetByteArrayAsync(url);
                        var file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fname, CreationCollisionOption.ReplaceExisting);
                        await FileIO.WriteBytesAsync(file, bytes);
                        await Task.Delay(80, ct); // Polite OSM rate limit
                    }
                    done++;
                    OsmProgressBar.Value = (done * 100.0) / Math.Max(1, total);
                    TxtOsmProgress.Text = string.Format("Downloaded {0} / {1} tiles", done, total);
                }
                TxtOsmProgress.Text = ct.IsCancellationRequested ? "Download cancelled." : "Offline region ready!";
                MetroAudio.PlaySuccess();
            }
            catch (Exception ex)
            {
                TxtOsmProgress.Text = "Stopped: " + ex.Message;
            }
            finally
            {
                _osmCts = null;
                await UpdateOsmStorageCountAsync();
            }
        }

        private void BtnOsmCancel_Click(object sender, RoutedEventArgs e)
        {
            _osmCts?.Cancel();
        }

        private async void BtnOsmClear_Click(object sender, RoutedEventArgs e)
        {
            var files = await ApplicationData.Current.LocalFolder.GetFilesAsync();
            foreach (var f in files)
            {
                if (f.Name.StartsWith("osm_")) await f.DeleteAsync();
            }
            OsmProgressBar.Value = 0;
            TxtOsmProgress.Text = "Cache cleared.";
            await UpdateOsmStorageCountAsync();
        }

        private async Task UpdateOsmStorageCountAsync()
        {
            var files = await ApplicationData.Current.LocalFolder.GetFilesAsync();
            int count = 0;
            ulong bytes = 0;
            foreach (var f in files)
            {
                if (f.Name.StartsWith("osm_"))
                {
                    count++;
                    var props = await f.GetBasicPropertiesAsync();
                    bytes += props.Size;
                }
            }
            TxtOsmStorage.Text = string.Format("Cached tiles: {0} ({1:F2} MB)", count, bytes / (1024.0 * 1024.0));
        }
         // ======================== SETTINGS ========================
        private void BtnSaveApiKey_Click(object sender, RoutedEventArgs e)
        {
            ApplicationData.Current.LocalSettings.Values["HereApiKey"] = GetHereApiKey();
            MetroAudio.PlaySuccess();
            MetroHaptics.PulseSubtle();
            RenderMap();
        }

        private void ToggleHaptics_Toggled(object sender, RoutedEventArgs e)
        {
            MetroHaptics.IsHapticsEnabled = ToggleHaptics.IsOn;
            ApplicationData.Current.LocalSettings.Values["Haptics"] = ToggleHaptics.IsOn;
        }

        private void ToggleVoice_Toggled(object sender, RoutedEventArgs e)
        {
            _voiceEnabled = ToggleVoice.IsOn;
            MetroAudio.IsMuted = !_voiceEnabled;
            ApplicationData.Current.LocalSettings.Values["Voice"] = _voiceEnabled;
        }

        private void ToggleOffline_Toggled(object sender, RoutedEventArgs e)
        {
            _forceOffline = ToggleOffline.IsOn;
            ApplicationData.Current.LocalSettings.Values["Offline"] = _forceOffline;
            RenderMap();
        }

        private void ToggleOledDefault_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isNavigating)
                OledOverlay.Visibility = ToggleOledDefault.IsOn ? Visibility.Visible : Visibility.Collapsed;
        }

        // ======================== MATH & FLEXIBLE POLYLINE ========================
        private static double LonToPixelX(double lon, int z) => ((lon + 180.0) / 360.0) * TileSize * (1 << z);
        private static double LatToPixelY(double lat, int z)
        {
            double sin = Math.Sin(lat * Math.PI / 180.0);
            double y = 0.5 - Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI);
            return y * TileSize * (1 << z);
        }
        private static double PixelXToLon(double px, int z) => (px / (TileSize * (1 << z))) * 360.0 - 180.0;
        private static double PixelYToLat(double py, int z)
        {
            double y = 0.5 - (py / (TileSize * (1 << z)));
            return 90.0 - 360.0 * Math.Atan(Math.Exp(-y * 2 * Math.PI)) / Math.PI;
        }
        private static int LonToTileX(double lon, int z) => Math.Max(0, Math.Min((1 << z) - 1, (int)Math.Floor((lon + 180.0) / 360.0 * (1 << z))));
        private static int LatToTileY(double lat, int z)
        {
            double rad = lat * Math.PI / 180.0;
            int n = 1 << z;
            int ty = (int)Math.Floor((1.0 - Math.Log(Math.Tan(rad) + 1.0 / Math.Cos(rad)) / Math.PI) / 2.0 * n);
            return Math.Max(0, Math.Min(n - 1, ty));
        }
        private static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371000.0;
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLon = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
        private static string FormatDistance(int meters)
        {
            return meters >= 1000 ? string.Format("{0:F1} km", meters / 1000.0) : string.Format("{0} m", meters);
        }

        private static List<Point> DecodeFlexiblePolyline(string encoded)
        {
            var result = new List<Point>();
            if (string.IsNullOrEmpty(encoded)) return result;
            const string table = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            int index = 0;

            Func<long> decodeUnsigned = () =>
            {
                long res = 0;
                int shift = 0;
                while (index < encoded.Length)
                {
                    int val = table.IndexOf(encoded[index++]);
                    if (val < 0) break;
                    res |= (long)(val & 0x1F) << shift;
                    if ((val & 0x20) == 0) break;
                    shift += 5;
                }
                return res;
            };
            Func<long> decodeSigned = () =>
            {
                long u = decodeUnsigned();
                return (u & 1) != 0 ? -(u >> 1) - 1 : (u >> 1);
            };

            decodeUnsigned(); // header version
            long header = decodeUnsigned();
            int precision = (int)(header & 0x0F);
            int thirdDim = (int)((header >> 4) & 0x07);
            double factor = Math.Pow(10, precision);

            long lat = 0, lon = 0;
            while (index < encoded.Length)
            {
                lat += decodeSigned();
                lon += decodeSigned();
                if (thirdDim != 0) decodeSigned();
                result.Add(new Point(lat / factor, lon / factor));
            }
            return result;
        }
    }
}

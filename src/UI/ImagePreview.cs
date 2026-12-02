using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using PixelLogic.Core;
using PixelLogic.Windows;
using Condition = PixelLogic.Core.Condition;
using Expression = PixelLogic.Core.Expression;

namespace PixelLogic.UI
{
    /// <summary>
    /// Live test of an image condition: similarity %, threshold, verdict, what the screen shows now and an outline on the
    /// screen. Captures run on a worker thread at the scan interval and use the same code as the engine.
    /// PixelLogic's own window is hidden from screen captures meanwhile, so it may cover the region.
    /// </summary>
    public class ImagePreview : StackPanel, IDisposable
    {
        readonly Condition condition;
        readonly ToggleButton button = new ToggleButton { HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly StackPanel body = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        readonly TextBlock percent = Ui.Text("", 26, "Text", true);
        readonly TextBlock verdict = Ui.Text("", 13, "Text", true);
        readonly Grid bar = new Grid { Height = 8, Margin = new Thickness(0, 6, 0, 8) };
        readonly Border fill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
        readonly Border marker = new Border { Width = 2, Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -3, 0, -3) };
        readonly Image now = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = 130 };
        readonly DispatcherTimer timer = new DispatcherTimer();
        ImageProbe probe;
        RegionOutline outline;
        bool busy, running;

        public event Action Started = delegate { };

        public ImagePreview(Condition c)
        {
            condition = c;
            SetButton();
            Children.Add(button);
            Children.Add(body);
            body.Children.Add(percent);
            bar.Children.Add(new Border { Background = Ui.Brush("Input"), CornerRadius = new CornerRadius(4) });
            bar.Children.Add(fill);
            bar.Children.Add(marker);
            body.Children.Add(bar);
            body.Children.Add(verdict);
            body.Children.Add(Ui.Margin(Ui.Text(L.T("On the screen now"), 12, "Muted"), 1, 10, 0, 4));
            RenderOptions.SetBitmapScalingMode(now, BitmapScalingMode.NearestNeighbor);
            body.Children.Add(new Border { Background = Ui.Brush("Input"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8), Child = now });
            button.Checked += delegate { Start(); };
            button.Unchecked += delegate { Dispose(); };
            Unloaded += delegate { Dispose(); };
            timer.Tick += delegate { Probe(); };
        }

        void SetButton() { button.Content = Ui.IconText(Ui.IconTarget, running ? L.T("Stop live preview") : L.T("Test / live preview")); }

        void Start()
        {
            running = true;
            Started();
            SetButton();
            App.Current.HideFromCapture(true);
            probe = new ImageProbe(App.Current.Platform.Screen);
            outline = new RegionOutline();
            body.Visibility = Visibility.Visible;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, App.Current.Settings.ScanInterval));
            timer.Start();
            Probe();
        }

        /// <summary>Stops the preview; it can be started again.</summary>
        public void Dispose()
        {
            if (!running) return;
            running = false;
            timer.Stop();
            outline.Dispose();
            App.Current.HideFromCapture(false);
            body.Visibility = Visibility.Collapsed;
            button.IsChecked = false;
            SetButton();
        }

        static double Number(string text) { return Expression.Eval(text, n => 0, (a, b) => a); }

        void Probe()
        {
            if (busy) return;
            busy = true;
            Condition c = condition.Clone(false);
            Task.Run(() =>
            {
                ImageProbe.Result r;
                double min = 0;
                try
                {
                    r = probe.Check(c, Number);
                    min = ImageProbe.MinSimilarity(c, Number);
                }
                catch (Exception ex) { r = new ImageProbe.Result { Error = ex.Message, Captured = new PixelBuffer() }; }
                Dispatcher.BeginInvoke((Action)(() =>
                {
                    busy = false;
                    if (running) Show(c, r, min);
                }));
            });
        }

        void Show(Condition c, ImageProbe.Result r, double min)
        {
            if (r.Error != null)
            {
                percent.Text = "–";
                verdict.Text = r.Error;
                verdict.Foreground = Ui.Brush("Bad");
                fill.Width = 0;
                outline.Hide();
                return;
            }
            bool passes = r.Match != c.Negate;
            percent.Text = L.F("{0}% similar", r.Similarity.ToString("0.0", CultureInfo.CurrentCulture));
            verdict.Text = (r.Match ? L.T("Image matches") : L.T("Image does not match")) + " → " + (passes ? L.T("condition is TRUE") : L.T("condition is FALSE"));
            verdict.Foreground = Ui.Brush(passes ? "Good" : "Warn");
            fill.Background = Ui.Brush(r.Match ? "Good" : "Warn");
            fill.Width = Math.Max(0, bar.ActualWidth * r.Similarity / 100);
            marker.Margin = new Thickness(Math.Max(0, Math.Min(bar.ActualWidth - 2, bar.ActualWidth * min / 100)), -3, 0, -3);
            marker.ToolTip = L.F("Required: {0}%", min);
            if (r.Captured.Width > 0) now.Source = Ui.ToSource(r.Captured);
            outline.Show(r.Found, r.Match);
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PixelLogic.Core;
using PixelLogic.UI;

namespace PixelLogic.Tests
{
    /// <summary>
    /// PixelLogic.Tests.exe ROOT texts                prints every UI text that has no translation
    /// PixelLogic.Tests.exe ROOT export               writes examples\practice-heal-and-click.json
    /// PixelLogic.Tests.exe ROOT shots [en|pl] DIR    renders the windows to PNG files
    /// PixelLogic.Tests.exe ROOT live SECONDS         runs the example against the practice window with REAL mouse and keyboard input
    /// </summary>
    static class DevTools
    {
        public static int Run(string[] args)
        {
            switch (args[1])
            {
                case "texts":
                    var pl = L.Parse(File.ReadAllText(Path.Combine(args[0], @"src\App\pl.txt")));
                    foreach (string t in Program.UiTexts().Where(t => !pl.ContainsKey(t))) Console.WriteLine(t.Replace("\n", "\\n"));
                    return 0;
                case "export":
                    Profile.WriteFile(Path.Combine(args[0], @"examples\practice-heal-and-click.json"), Examples.Practice().ToJson());
                    return 0;
                case "shots": Shots(args[2], args[3]); return 0;
                case "live": return Live(int.Parse(args[2]));
                default: return 2;
            }
        }

        static App NewApp(string language)
        {
            string data = Path.Combine(Path.GetTempPath(), "PixelLogic.Tests." + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("PIXELLOGIC_DATA", data);
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "settings.json"), "{\"language\":\"" + language + "\"}");
            var app = new App();
            app.Init();
            return app;
        }

        static void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { t.Stop(); frame.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(frame);
        }

        static void Save(Window w, string path)
        {
            w.UpdateLayout();
            Wait(400);
            var content = (FrameworkElement)w.Content;
            var v = new DrawingVisual();
            using (DrawingContext d = v.RenderOpen())
            {
                var r = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
                d.DrawRectangle(w.Background, null, r);
                d.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = r, Stretch = Stretch.None }, null, r);
            }
            var b = new RenderTargetBitmap((int)(content.ActualWidth * 1.5), (int)(content.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            b.Render(v);
            var e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using (FileStream f = File.Create(path)) e.Save(f);
        }

        static void Shots(string language, string dir)
        {
            App app = NewApp(language);
            Directory.CreateDirectory(dir);
            Window w = app.Window;
            w.ShowActivated = false;
            w.Width = 1320;
            w.Height = 860;
            w.Show();
            Save(w, Path.Combine(dir, "empty.png"));
            Editor ed = app.Editor;
            ed.Load(Examples.Practice(), null);
            Save(w, Path.Combine(dir, "main.png"));
            Block click = ed.Function.AllBlocks().Last(b => b.Type == "click");
            ed.Select(ed.Function, click, null);
            foreach (Expander x in Find<Expander>(w)) x.IsExpanded = true;
            Save(w, Path.Combine(dir, "click.png"));
            foreach (Expander x in Find<Expander>(w)) x.IsExpanded = false;

            PracticeArena arena = PracticeArena.Open();
            Function heal = ed.Profile.Functions[1];
            ed.Select(heal, null, null);
            Save(w, Path.Combine(dir, "function.png"));
            ed.Select(heal, heal.Blocks[0], null);
            Wait(2500);
            System.Windows.Controls.Primitives.ToggleButton live = Find<ImagePreview>(w).Select(p => (System.Windows.Controls.Primitives.ToggleButton)p.Children[0]).First();
            live.IsChecked = true;
            Wait(700);
            Save(w, Path.Combine(dir, "preview.png"));
            live.IsChecked = false;
            using (var b = PixelLogic.Windows.WinScreen.CaptureBitmap(new RectI(PracticeArena.OriginX, PracticeArena.OriginY, arena.Width, arena.Height))) b.Save(Path.Combine(dir, "practice.png"));
            arena.Close();

            app.Settings.HotkeyStart = "F6";
            var s = new SettingsWindow(app) { Height = 1330, ShowActivated = false };
            s.Show();
            Save(s, Path.Combine(dir, "settings.png"));
            s.Close();
        }

        static System.Collections.Generic.IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(o, i);
                if (c is T) yield return (T)c;
                foreach (T t in Find<T>(c).ToList()) yield return t;
            }
        }

        static int Live(int seconds)
        {
            App app = NewApp("en");
            app.Engine.Logged += e => Console.WriteLine(e.Time.ToString("HH:mm:ss.fff") + " " + e.Level + " " + e.Text);
            PracticeArena arena = PracticeArena.Open();
            arena.CaptchaEvery = seconds * 10;
            Wait(1500);
            TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
            app.Engine.Start(Examples.Practice(), app.Settings.ToEngineOptions());
            Wait(seconds * 1000);
            double used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / seconds / 10;
            Console.WriteLine("state " + app.Engine.State + ", clicks " + arena.Clicks + ", heals " + arena.Heals + ", captcha " + arena.CaptchaVisible +
                ", hit area x " + arena.Hits.Min(p => p.X) + ".." + arena.Hits.Max(p => p.X) + " y " + arena.Hits.Min(p => p.Y) + ".." + arena.Hits.Max(p => p.Y) +
                ", CPU " + used.ToString("0.0") + "% of one core (including the practice window)");
            app.Engine.Stop();
            app.Engine.Join(1000);
            arena.Close();
            return 0;
        }
    }
}

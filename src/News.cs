using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Pack
{
    internal sealed partial class MainWindow
    {
        readonly Brush newsSurface = Surface("#E3352330", "#D5231E3D");
        readonly Brush newsHover = Surface("#F4482931", "#EF36285B");
        readonly Brush newsMarked = Surface("#F1552F2A", "#EB402969");
        readonly Brush newsEdge = Surface("#814738", "#523A78");
        readonly Brush newsFocus = Surface("#FF9358", "#AF8AFF");
        readonly Brush newsLight = Paint("#CCB4FF");
        readonly Brush tangerine = Paint("#FFB16A");
        readonly Brush newsButton = Surface("#BC522D", "#7641C4");
        readonly Brush newsPanel = new LinearGradientBrush(new GradientStopCollection {
            new GradientStop(Color.FromRgb(34, 18, 25), 0),
            new GradientStop(Color.FromRgb(15, 12, 24), .47),
            new GradientStop(Color.FromRgb(26, 17, 48), 1)
        }, 32);
        Brush defaultPanel;
        DiscoveryHistory history;
        Func<DateTime> clock;
        readonly HashSet<string> recent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly DispatcherTimer newsTimer = new DispatcherTimer();
        AnimationClock glowClock, crestClock;
        Gif pausedMovie;
        bool visualsPaused;

        static AnimationClock Pulse(double from, double to, double seconds, int fps)
        {
            var pulse = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Timeline.SetDesiredFrameRate(pulse, fps);
            return pulse.CreateClock();
        }

        void InitCrest()
        {
            Find<Image>("Crest").Source = ReadImage("gf1r3.png");
            if (!SystemParameters.ClientAreaAnimation) return;
            // Fade only the cached background. The two blur radii never animate.
            crestClock = Pulse(.56, .96, 4, 15);
            Find<Grid>("CrestLayer").ApplyAnimationClock(UIElement.OpacityProperty, crestClock);
            overlay.IsVisibleChanged += (s,e) => SyncCrest();
        }

        void SyncCrest()
        {
            if (visualsPaused || overlay.IsVisible) crestClock?.Controller.Pause();
            else crestClock?.Controller.Resume();
        }

        void PauseVisuals()
        {
            visualsPaused = true;
            SyncCrest();
            glowClock?.Controller.Pause();
            newsTimer.Stop();
            if (movie?.Playing == true)
            {
                pausedMovie = movie;
                movie.Toggle();
            }
        }

        void ResumeVisuals()
        {
            visualsPaused = false;
            SyncCrest();
            if (movie != null && movie == pausedMovie && !movie.Playing) movie.Toggle();
            pausedMovie = null;
            RefreshNewItems();
            if (recent.Count > 0) {
                glowClock?.Controller.Resume();
                newsTimer.Start();
            }
        }

        void StartNews(string home, Func<DateTime> utcNow)
        {
            clock = utcNow;
            defaultPanel = Find<Grid>("Panel").Background;
            newsTimer.Tick += (s,e) => RefreshNewItems();
            var glow = new GradientStop(Color.FromRgb(255, 222, 152), .35);
            var shimmer = new LinearGradientBrush(new GradientStopCollection {
                new GradientStop(Color.FromRgb(255, 121, 51), 0), glow,
                new GradientStop(Color.FromRgb(255, 139, 66), 1)
            }, 0);
            if (SystemParameters.ClientAreaAnimation)
            {
                glowClock = Pulse(.06, .94, 2.4, 24);
                glow.ApplyAnimationClock(GradientStop.OffsetProperty, glowClock);
            }
            tabs[News].Foreground = shimmer;
            if (!demo) return;
            try { history = LoadHistory(home); }
            catch (Exception) { notice = "Не удалось прочитать историю новинок."; }
        }

        DiscoveryHistory LoadHistory(string home)
        {
            var loaded = new DiscoveryHistory(home, catalog);
            loaded.Observe(catalog.items, clock());
            return loaded;
        }

        // Expiration is independent of the network, downloads, the current page and selection.
        internal void RefreshNewItems()
        {
            if (disposed || history == null) return;
            var now = clock();
            if (recent.Any(id => !history.IsNew(id, now))) Render();
        }

        void RenderNews()
        {
            newsTimer.Stop();
            recent.Clear();
            var now = clock();
            if (history != null && Compatible)
                foreach (var item in available.Values)
                    if (history.IsNew(item.id, now)) recent.Add(item.id);
            bool hasNews = recent.Count > 0;
            if (hasNews) {
                var expires = recent.Min(id => history.FirstSeen(id).Value).AddDays(1);
                // Recheck the wall clock periodically in case of sleep or a clock adjustment.
                newsTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Min(30000, (expires - now).TotalMilliseconds)));
                if (!InBackground) newsTimer.Start();
            }
            if (hasNews && !InBackground) glowClock?.Controller.Resume();
            else glowClock?.Controller.Pause();
            tabs[News].Visibility = Show(hasNews);
            Text("NewsCount").Text = recent.Count.ToString();

            // Respect navigation during startup, including "Open updates" from the tray.
            if (chooseInitialTab && !initializing) {
                page = hasNews ? News : Mods;
                chooseInitialTab = false;
            }
            if (page == News && !hasNews) page = Mods;
            if (tabs[page].IsChecked != true) tabs[page].IsChecked = true;

            bool news = page == News;
            Find<Grid>("Panel").Background = news ? newsPanel : defaultPanel;
            all.Tag = news ? "News" : null;
            Text("Total").Foreground = Find<System.Windows.Shapes.Path>("BoxIcon").Stroke = news ? tangerine : mint;
            Find<Border>("Progress").Background = news ? newsFocus : mint;
            apply.Background = news ? newsButton : (Brush)window.Resources["Primary"];
            apply.BorderBrush = news ? newsFocus : (Brush)window.Resources["Lilac"];
        }
    }
}

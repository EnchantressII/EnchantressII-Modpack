#if !ISOLATED_TESTS
#error The notification test must have a private AppID, URI handlers and temporary home.
#endif
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml;
using Microsoft.Win32;
using Windows.UI.Notifications;

namespace Pack
{
    internal static class UpdateNoticeTests
    {
        const string Probe = "Toast probe.exe";
        const string TestMessage = "Тест 1.2.1 · Доступны обновления.";
        const string Classes = @"Software\Classes\";

        static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void ExpectRefusal(string home, string worker)
        {
            try { UpdateNotice.Install(home, worker); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Unsafe registration accepted");
        }

        static bool Missing(string name)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Classes + name);
            return key == null;
        }

        static void CheckButton(string scheme, string argument, int expected, string worker)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Classes + scheme + @"\shell\open\command");
            Need((string)key?.GetValue("") == "\"" + worker + "\" " + argument, "Unexpected command");
            // Ask the Windows shell to launch the isolated copy. The incoming URI
            // must never appear in its arguments or influence the selected action.
            using var child = Process.Start(new ProcessStartInfo(scheme + "://run/?ignored=1") {
                UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, ErrorDialog = false
            });
            Need(child != null && child.WaitForExit(5000) && child.ExitCode == expected,
                "Unexpected protocol activation for " + argument);
        }

        static void CheckXml()
        {
            const string sample = "Тест 1.2.1 <action/> & \"текст\"";
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(UpdateNotice.Content(sample));
            Need(doc.SelectSingleNode("/toast/visual/binding/text")?.InnerText == sample &&
                 doc.SelectSingleNode("/toast/audio/@silent")?.Value == "true" &&
                 doc.SelectSingleNode("/toast/@activationType")?.Value == "protocol" &&
                 doc.SelectSingleNode("/toast/@launch")?.Value == UpdateNotice.Open + "://run",
                 "Text escaping, activation or mute");
            var buttons = doc.SelectNodes("/toast/actions/action[@activationType='protocol']");
            Need(buttons.Count == 2 && buttons[0].Attributes["content"].Value == "Открыть" &&
                 buttons[0].Attributes["arguments"].Value == UpdateNotice.Open + "://run" &&
                 buttons[1].Attributes["content"].Value == "Напомнить позже" &&
                 buttons[1].Attributes["arguments"].Value == UpdateNotice.Later + "://run",
                 "Action labels and protocol targets");
            doc.LoadXml(UpdateNotice.Content(TestMessage + "\n" + sample + "\nЕщё одна строка"));
            Need(doc.SelectSingleNode("/toast/visual/binding/text[1]")?.InnerText == TestMessage &&
                 doc.SelectSingleNode("/toast/visual/binding/text[2]")?.InnerText == sample + "\nЕщё одна строка",
                 "Separate heading and body");
        }

        static int SendOnce()
        {
            var notifier = ToastNotificationManager.CreateToastNotifier(UpdateNotice.AppId);
            var setting = UpdateNotice.Setting(notifier);
            Console.WriteLine("Notification setting: " + (setting?.ToString() ?? "first use"));
            if (setting.HasValue && setting != NotificationSetting.Enabled) return 3;
            bool accepted = UpdateNotice.Show(UpdateNotice.Home, TestMessage);
            Console.WriteLine("After native submission: " + (UpdateNotice.Setting(notifier)?.ToString() ?? "no record"));
            var timeout = Stopwatch.StartNew();
            do
            {
                Thread.Sleep(125);
                ToastNotification delivered;
                try
                {
                    delivered = ToastNotificationManager.History.GetHistory(UpdateNotice.AppId)
                        .SingleOrDefault(n => n.Tag == "modpack" && n.Group == "updates");
                }
                catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) { continue; }
                if (delivered != null)
                {
                    Need(delivered.Content.GetXml().Contains(TestMessage), "Unexpected toast content");
                    Console.WriteLine("Confirmed one notification via Windows Action Center.");
                    return accepted ? 0 : 5;
                }
            } while (timeout.ElapsedMilliseconds < 5000);
            Console.WriteLine("Not confirmed in Windows notification history. Accepted: " + accepted);
            return 4;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            if (Path.GetFileName(exe) == Probe)
                return args.Length != 1 ? 1 : args[0] == "--updates" ? 11 : args[0] == "--remind-later" ? 12 : 2;
            if (args.Length != 0 && (args.Length != 1 || args[0] != "--send")) return 2;
            string home = UpdateNotice.Home;
            string worker = Path.Combine(home, Probe);
            var keys = new[] { UpdateNotice.Application, UpdateNotice.Open, UpdateNotice.Later };
            string id = Path.GetFileName(home).Substring("ModpackToast-".Length);
            string testSettings = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + UpdateNotice.AppId;
            Need(Guid.TryParseExact(id, "N", out _) && keys.All(k => k.Contains(id)) &&
                Path.GetDirectoryName(home) == Path.GetTempPath().TrimEnd('\\') &&
                !Directory.Exists(home) && keys.All(Missing), "Test isolation required");
            using (var prior = Registry.CurrentUser.OpenSubKey(testSettings))
                Need(prior == null, "Test notification identity already present");
            Directory.CreateDirectory(home);
            try
            {
                CheckXml();
                File.Copy(exe, worker);
                ExpectRefusal(home, exe);
                ExpectRefusal(Path.GetDirectoryName(home), worker);
                // Simulate prior ownership in a key created by this test only.
                string collision = Classes + UpdateNotice.Later;
                using (var other = Registry.CurrentUser.CreateSubKey(collision)) other.SetValue("", id);
                try
                {
                    ExpectRefusal(home, worker);
                    UpdateNotice.Remove(home);
                    using var other = Registry.CurrentUser.OpenSubKey(collision);
                    Need((string)other?.GetValue("") == id && Missing(UpdateNotice.Open) &&
                        Missing(UpdateNotice.Application), "Foreign association changed");
                }
                finally { Registry.CurrentUser.DeleteSubKey(collision, false); }

                UpdateNotice.Install(home, worker);
                UpdateNotice.Install(home, worker);
                UpdateNotice.Remove(Path.GetDirectoryName(home));
                using (var app = Registry.CurrentUser.OpenSubKey(Classes + UpdateNotice.Application))
                    Need((string)app?.GetValue("DisplayName") == "Wot Modpack by EnchantressII", "AppID");
                CheckButton(UpdateNotice.Open, "--updates", 11, worker);
                CheckButton(UpdateNotice.Later, "--remind-later", 12, worker);
                using (var command = Registry.CurrentUser.OpenSubKey(
                    Classes + UpdateNotice.Later + @"\shell\open\command", true))
                {
                    var original = command.GetValue("");
                    try
                    {
                        command.SetValue("", id);
                        ExpectRefusal(home, worker);
                        Need((string)command.GetValue("") == id, "Reassigned protocol overwritten");
                    }
                    finally { command.SetValue("", original); }
                }
                Console.WriteLine("Silent XML, ownership, idempotency and both shell actions OK.");
                return args.Length == 1 ? SendOnce() : 0;
            }
            finally
            {
                UpdateNotice.Remove(home);
                UpdateNotice.Remove(home);
                // This per-run GUID did not exist before our test.
                Registry.CurrentUser.DeleteSubKey(testSettings, false);
                File.Delete(worker);
                Directory.Delete(home);
                Need(keys.All(Missing), "Registration left behind");
                Console.WriteLine("Temporary profile and three test registrations removed.");
            }
        }
    }
}

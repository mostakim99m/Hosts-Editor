// Window behaviour. The look lives in UI.xaml, which is embedded in the exe.
// Written for the C# 5 compiler that ships with Windows: no $"", ?. or nameof.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Hosts Editor")]
[assembly: AssemblyProduct("Hosts Editor")]
[assembly: AssemblyCompany("Mostakim Alam")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace HostsEditor
{
    public class Group
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Hint { get; set; }
        public int Count { get; set; }
    }

    public class App
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                string path = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
                App app = new App(path);
                Application wpf = new Application();
                wpf.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    e.Handled = true;
                    MessageBox.Show(e.Exception.Message, "Hosts Editor", MessageBoxButton.OK, MessageBoxImage.Error);
                };
                wpf.Run(app.window);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Hosts Editor could not start.\n\n" + ex.Message, "Hosts Editor", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        readonly Window window;
        readonly string dataFolder;
        readonly HostsStore store;

        HostsDocument doc;
        string savedText = "";
        readonly List<string> undo = new List<string>();
        List<HostLine> shown = new List<HostLine>(); // rows currently in the list
        HostLine editing;
        string groupKey = "all";
        bool filling, dark, allowClose, textMode;
        Action askYes, askAlt;
        DispatcherTimer statusTimer, searchTimer;

        // Named elements from UI.xaml
        Grid root, main, overlay;
        ListBox groups, rows, backList;
        TextBlock heading, status, emptyTitle, emptyBody, editTitle, editError, askTitle, askBody, backEmpty;
        TextBox search, raw, hostBox, ipBox, noteBox;
        Border bar, editCard, askCard, backCard, aboutCard;
        FrameworkElement empty, tools;
        Button undoBtn, discardBtn, saveBtn, themeBtn, editOk, askYesBtn, askAltBtn, askNoBtn;
        RadioButton listMode, textModeBtn, toBlock, toLocal, toOther;
        CheckBox wwwBox;

        T Get<T>(string name) where T : class
        {
            T e = window.FindName(name) as T;
            if (e == null) throw new InvalidOperationException("UI element missing: " + name);
            return e;
        }

        App(string path)
        {
            dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HostsEditor");
            store = new HostsStore(path, dataFolder);

            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("UI.xaml")) window = (Window)XamlReader.Load(s);
            using (Stream s = asm.GetManifestResourceStream("app.ico"))
                window.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            FindElements();
            SetTheme(ReadThemeChoice());
            Wire();
            Load();
        }

        void FindElements()
        {
            root = Get<Grid>("Root"); main = Get<Grid>("Main"); overlay = Get<Grid>("Overlay");
            groups = Get<ListBox>("Groups"); rows = Get<ListBox>("Rows"); backList = Get<ListBox>("BackList");
            heading = Get<TextBlock>("Heading"); status = Get<TextBlock>("Status");
            emptyTitle = Get<TextBlock>("EmptyTitle"); emptyBody = Get<TextBlock>("EmptyBody");
            editTitle = Get<TextBlock>("EditTitle"); editError = Get<TextBlock>("EditError");
            askTitle = Get<TextBlock>("AskTitle"); askBody = Get<TextBlock>("AskBody"); backEmpty = Get<TextBlock>("BackEmpty");
            search = Get<TextBox>("Search"); raw = Get<TextBox>("Raw");
            hostBox = Get<TextBox>("HostBox"); ipBox = Get<TextBox>("IpBox"); noteBox = Get<TextBox>("NoteBox");
            bar = Get<Border>("Bar"); editCard = Get<Border>("EditCard"); askCard = Get<Border>("AskCard"); backCard = Get<Border>("BackCard"); aboutCard = Get<Border>("AboutCard");
            empty = Get<FrameworkElement>("Empty"); tools = Get<FrameworkElement>("Tools");
            undoBtn = Get<Button>("UndoBtn"); discardBtn = Get<Button>("DiscardBtn"); saveBtn = Get<Button>("SaveBtn");
            themeBtn = Get<Button>("ThemeBtn"); editOk = Get<Button>("EditOk");
            askYesBtn = Get<Button>("AskYes"); askAltBtn = Get<Button>("AskAlt"); askNoBtn = Get<Button>("AskNo");
            listMode = Get<RadioButton>("ListMode"); textModeBtn = Get<RadioButton>("TextMode");
            toBlock = Get<RadioButton>("ToBlock"); toLocal = Get<RadioButton>("ToLocal"); toOther = Get<RadioButton>("ToOther");
            wwwBox = Get<CheckBox>("WwwBox");
        }

        void Wire()
        {
            // Window
            Get<Button>("MinBtn").Click += delegate { window.WindowState = WindowState.Minimized; };
            Get<Button>("MaxBtn").Click += delegate
            {
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            Get<Button>("CloseBtn").Click += delegate { window.Close(); };
            // A maximized window without a system title bar hangs slightly over the screen edges.
            window.StateChanged += delegate { root.Margin = new Thickness(window.WindowState == WindowState.Maximized ? 7 : 0); };
            window.Closing += OnClosing;
            window.PreviewKeyDown += OnKey;
            window.SourceInitialized += delegate
            {
                int round = 2; // rounded corners on Windows 11, ignored elsewhere
                try { DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 33, ref round, 4); }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            };

            // Sidebar
            groups.SelectionChanged += delegate
            {
                if (filling || groups.SelectedItem == null) return;
                groupKey = ((Group)groups.SelectedItem).Key;
                if (textMode) listMode.IsChecked = true; else ShowRows();
            };
            themeBtn.Click += delegate { SetTheme(!dark); SaveThemeChoice(); };
            Get<Button>("BackupsBtn").Click += delegate { OpenBackups(); };

            // About
            Get<TextBlock>("AboutVersion").Text = "Version " + Assembly.GetExecutingAssembly().GetName().Version.ToString(2);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                Get<Image>("AboutIcon").Source = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
                    .Frames.OrderByDescending(f => f.PixelWidth).First();
            Get<Button>("AboutBtn").Click += delegate { OpenOverlay(aboutCard, Get<Button>("AboutClose")); };
            Get<Button>("AboutClose").Click += delegate { CloseOverlay(); };

            // List
            searchTimer = new DispatcherTimer();
            searchTimer.Interval = TimeSpan.FromMilliseconds(150);
            searchTimer.Tick += delegate { searchTimer.Stop(); ShowRows(); };
            search.TextChanged += delegate { searchTimer.Stop(); searchTimer.Start(); };
            Get<Button>("AddBtn").Click += delegate { OpenEditor(null); };
            rows.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButton));
            rows.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e)
            {
                FrameworkElement el = e.OriginalSource as FrameworkElement;
                HostLine line = el == null ? null : el.DataContext as HostLine;
                if (line != null && !InsideButton(el)) OpenEditor(line);
            };

            // Text
            listMode.Checked += delegate { SetTextMode(false); };
            textModeBtn.Checked += delegate { SetTextMode(true); };
            raw.TextChanged += delegate { if (!filling) UpdateBar(); };

            // Bottom bar
            statusTimer = new DispatcherTimer();
            statusTimer.Interval = TimeSpan.FromSeconds(5);
            statusTimer.Tick += delegate { statusTimer.Stop(); UpdateBar(); };
            undoBtn.Click += delegate { Undo(); };
            discardBtn.Click += delegate { Replace(savedText); };
            saveBtn.Click += delegate { Save(null); };

            // Dialogs
            Get<Button>("EditCancel").Click += delegate { CloseOverlay(); };
            editOk.Click += delegate { ApplyEditor(); };
            RoutedEventHandler destination = delegate
            {
                bool other = toOther.IsChecked == true;
                ipBox.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
                if (other && toOther.IsKeyboardFocusWithin) ipBox.Focus();
            };
            toBlock.Checked += destination; toLocal.Checked += destination; toOther.Checked += destination;
            askYesBtn.Click += delegate { Action a = askYes; CloseOverlay(); if (a != null) a(); };
            askAltBtn.Click += delegate { Action a = askAlt; CloseOverlay(); if (a != null) a(); };
            askNoBtn.Click += delegate { CloseOverlay(); };
            Get<Button>("BackClose").Click += delegate { CloseOverlay(); };
            Get<Button>("BackFolder").Click += delegate
            {
                Directory.CreateDirectory(store.BackupFolder);
                Process.Start("explorer.exe", "\"" + store.BackupFolder + "\"");
            };
            backList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnBackupButton));
        }

        // ---------- State ----------

        string CurrentText() { return textMode ? HostsDocument.Normalize(raw.Text) : doc.ToText(); }
        bool IsDirty() { return CurrentText() != savedText; }

        void Load()
        {
            try { savedText = store.Read(); }
            catch (Exception ex)
            {
                if (doc == null) doc = HostsDocument.FromText("");
                Refresh();
                Ask("Can't read the hosts file", ex.Message, "Try again", Load, null, null, "Close");
                return;
            }
            undo.Clear();
            SetContent(savedText);
        }

        void SetContent(string text)
        {
            doc = HostsDocument.FromText(text);
            if (textMode) { filling = true; raw.Text = text.Replace("\n", "\r\n"); filling = false; }
            Refresh();
        }

        void Remember()
        {
            undo.Add(CurrentText());
            if (undo.Count > 30) undo.RemoveAt(0);
        }

        void Replace(string text) { Remember(); SetContent(text); }

        void Undo()
        {
            if (undo.Count == 0) return;
            string text = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            SetContent(text);
        }

        void SetTextMode(bool on)
        {
            if (on == textMode) return;
            if (on)
            {
                string text = doc.ToText();
                textMode = true;
                filling = true; raw.Text = text.Replace("\n", "\r\n"); filling = false;
            }
            else
            {
                string text = HostsDocument.Normalize(raw.Text);
                textMode = false;
                if (text != doc.ToText()) { undo.Add(doc.ToText()); doc = HostsDocument.FromText(text); }
            }
            rows.Visibility = tools.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            raw.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
            if (on) raw.Focus();
        }

        // ---------- Showing ----------

        static string KeyOf(HostLine l) { return l.Kind == "Other" ? l.Ip.ToLowerInvariant() : l.Kind; }

        void Refresh()
        {
            doc.FindConflicts();
            Dictionary<string, int> counts = new Dictionary<string, int>();
            int total = 0;
            foreach (HostLine l in doc.Lines)
            {
                if (!l.IsEntry) continue;
                total++;
                int n;
                counts.TryGetValue(KeyOf(l), out n);
                counts[KeyOf(l)] = n + 1;
            }

            List<Group> list = new List<Group>();
            list.Add(MakeGroup("all", "All hosts", "Everything in the hosts file", total));
            list.Add(MakeGroup("Blocked", "Blocked", "Sent to 0.0.0.0, so they do not open", Count(counts, "Blocked")));
            list.Add(MakeGroup("Local", "This PC", "Sent to 127.0.0.1 or ::1", Count(counts, "Local")));
            foreach (KeyValuePair<string, int> p in counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal))
                if (p.Key != "Blocked" && p.Key != "Local") list.Add(MakeGroup(p.Key, p.Key, "Sent to " + p.Key, p.Value));

            Group sel = list.FirstOrDefault(g => g.Key == groupKey) ?? list[0];
            groupKey = sel.Key;
            filling = true;
            groups.ItemsSource = list;
            groups.SelectedItem = textMode ? null : sel;
            filling = false;

            ShowRows();
            UpdateBar();
        }

        static int Count(Dictionary<string, int> counts, string key) { int n; counts.TryGetValue(key, out n); return n; }

        static Group MakeGroup(string key, string name, string hint, int count)
        {
            Group g = new Group();
            g.Key = key; g.Name = name; g.Hint = hint; g.Count = count;
            return g;
        }

        void ShowRows()
        {
            if (textMode) { heading.Text = "Hosts file"; empty.Visibility = Visibility.Collapsed; return; }
            Group g = groups.SelectedItem as Group;
            heading.Text = g == null ? "All hosts" : g.Name;

            string q = search.Text.Trim();
            shown = doc.Lines.Where(l => l.IsEntry
                && (groupKey == "all" || KeyOf(l) == groupKey)
                && (q.Length == 0 || Has(l.Hosts, q) || Has(l.Ip, q) || Has(l.Comment, q))).ToList();
            rows.ItemsSource = shown;

            empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (q.Length > 0) { emptyTitle.Text = "Nothing matches \"" + q + "\""; emptyBody.Text = "Check the spelling, or look in All hosts."; }
            else if (groupKey == "Blocked") { emptyTitle.Text = "No sites are blocked"; emptyBody.Text = "Add a host and send it nowhere to stop it from opening on this PC."; }
            else { emptyTitle.Text = "No hosts here yet"; emptyBody.Text = "Add one to block a site or send its name to an address you choose."; }
        }

        static bool Has(string text, string q) { return text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }

        void UpdateBar()
        {
            bool dirty = IsDirty();
            if (statusTimer != null && statusTimer.IsEnabled && !dirty) return; // let the "Saved" message finish
            if (statusTimer != null) statusTimer.Stop();
            status.Text = "Unsaved changes";
            discardBtn.Visibility = saveBtn.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
            undoBtn.Visibility = dirty && !textMode && undo.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            bar.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowStatus(string text)
        {
            if (IsDirty()) return;
            statusTimer.Stop();
            status.Text = text;
            undoBtn.Visibility = discardBtn.Visibility = saveBtn.Visibility = Visibility.Collapsed;
            bar.Visibility = Visibility.Visible;
            statusTimer.Start();
        }

        // ---------- Rows ----------

        static bool InsideButton(DependencyObject d)
        {
            while (d != null && !(d is ListBoxItem))
            {
                if (d is ButtonBase) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : null;
            }
            return false;
        }

        void OnRowButton(object sender, RoutedEventArgs e)
        {
            FrameworkElement b = e.OriginalSource as FrameworkElement;
            HostLine line = b == null ? null : b.DataContext as HostLine;
            if (line == null) return;
            string tag = b.Tag as string;
            if (tag == "toggle") Toggle(new List<HostLine> { line });
            else if (tag == "edit") OpenEditor(line);
            else if (tag == "delete") Delete(new List<HostLine> { line });
        }

        List<HostLine> Selected() { return rows.SelectedItems.Cast<HostLine>().ToList(); }

        void Toggle(List<HostLine> lines)
        {
            if (lines.Count == 0) return;
            Remember();
            bool on = !lines[0].Enabled;
            foreach (HostLine l in lines) l.SetEnabled(on);
            doc.FindConflicts();
            UpdateBar();
        }

        void Delete(List<HostLine> lines)
        {
            if (lines.Count == 0) return;
            Remember();
            int at = rows.SelectedIndex;
            HashSet<HostLine> gone = new HashSet<HostLine>(lines);
            doc.Lines.RemoveAll(gone.Contains);
            Refresh();
            if (shown.Count > 0 && at >= 0) FocusRow(shown[Math.Min(at, shown.Count - 1)]);
        }

        void FocusRow(object item)
        {
            rows.SelectedItem = item;
            rows.ScrollIntoView(item);
            window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                UIElement c = rows.ItemContainerGenerator.ContainerFromItem(item) as UIElement;
                if (c != null) c.Focus();
            }));
        }

        // ---------- Add / edit ----------

        void OpenEditor(HostLine line)
        {
            editing = line;
            editTitle.Text = line == null ? "Add host" : "Edit host";
            editOk.Content = line == null ? "Add host" : "Update host";
            hostBox.Text = line == null ? "" : string.Join(" ", line.Names);
            noteBox.Text = line == null ? "" : line.Comment;
            wwwBox.IsChecked = false;
            wwwBox.Visibility = line == null ? Visibility.Visible : Visibility.Collapsed;
            editError.Visibility = Visibility.Collapsed;

            string ip = line != null ? line.Ip : groupKey == "all" || groupKey == "Blocked" ? "0.0.0.0" : groupKey == "Local" ? "127.0.0.1" : groupKey;
            ipBox.Text = "";
            if (ip == "0.0.0.0") toBlock.IsChecked = true;
            else if (ip == "127.0.0.1") toLocal.IsChecked = true;
            else { toOther.IsChecked = true; ipBox.Text = ip; }

            OpenOverlay(editCard, hostBox);
            hostBox.SelectAll();
        }

        void EditorError(string text, TextBox box)
        {
            editError.Text = text;
            editError.Visibility = Visibility.Visible;
            box.Focus();
        }

        void ApplyEditor()
        {
            List<string> names = new List<string>();
            string error = Rules.ReadNames(hostBox.Text, names);
            if (error != null) { EditorError(error, hostBox); return; }

            string ip = toBlock.IsChecked == true ? "0.0.0.0" : toLocal.IsChecked == true ? "127.0.0.1" : ipBox.Text.Trim();
            if (!Rules.IsIp(ip)) { EditorError("Enter a full IP address, for example 192.168.1.20.", ipBox); return; }

            if (editing == null && wwwBox.IsChecked == true)
                foreach (string n in names.ToArray())
                    if (!n.StartsWith("www.") && !names.Contains("www." + n)) names.Add("www." + n);

            // Windows reads at most 9 names per line. New hosts get a line each so they can be switched separately.
            int perLine = editing == null ? 1 : 9;
            bool on = editing == null || editing.Enabled;
            List<HostLine> made = new List<HostLine>();
            for (int i = 0; i < names.Count; i += perLine)
                made.Add(HostLine.Create(on, ip, names.Skip(i).Take(perLine), noteBox.Text));

            Remember();
            if (editing == null) doc.Append(made);
            else
            {
                int at = doc.Lines.IndexOf(editing);
                doc.Lines.RemoveAt(at);
                doc.Lines.InsertRange(at, made);
            }
            if (groupKey != "all") groupKey = KeyOf(made[0]);
            search.Text = "";
            CloseOverlay();
            Refresh();
            FocusRow(made[0]);
        }

        // ---------- Save ----------

        void Save(Action then) { Save(then, false); }

        void Save(Action then, bool overwrite)
        {
            string text = CurrentText();
            try
            {
                if (!overwrite && store.Read() != savedText)
                {
                    Ask("The hosts file was changed elsewhere",
                        "Another program edited it after you opened it here. Overwriting keeps your version; theirs is saved in Backups.",
                        "Overwrite", delegate { Save(then, true); }, "Load theirs", Load, "Cancel");
                    return;
                }
                store.Write(text);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is System.Security.SecurityException)) throw;
                Ask("Can't save the hosts file",
                    ex.Message + "\n\nAntivirus software often protects this file. Allow Hosts Editor there, then try again.",
                    "Try again", delegate { Save(then, overwrite); }, null, null, "Cancel");
                return;
            }
            savedText = text;
            undo.Clear();
            UpdateBar();
            if (then != null) { FlushDns(null); then(); return; }
            FlushDns(delegate(bool ok)
            {
                ShowStatus(ok ? "Saved. Restart your browser if a site still opens the old way."
                              : "Saved, but the DNS cache was not cleared. Restart your PC if a site still opens the old way.");
            });
        }

        void FlushDns(Action<bool> done)
        {
            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns");
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            Process p;
            try { p = Process.Start(info); }
            catch (Win32Exception) { if (done != null) done(false); return; }
            if (done == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = p.WaitForExit(10000) && p.ExitCode == 0;
                window.Dispatcher.BeginInvoke(new Action(delegate { done(ok); }));
            });
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            if (allowClose || !IsDirty()) return;
            e.Cancel = true;
            Action quit = delegate
            {
                allowClose = true;
                window.Dispatcher.BeginInvoke(new Action(window.Close));
            };
            Ask("Save your changes?", "They won't take effect until the hosts file is saved.",
                "Save changes", delegate { Save(quit); }, "Don't save", quit, "Keep editing");
        }

        // ---------- Backups ----------

        void OpenBackups()
        {
            List<Backup> list = store.Backups();
            backList.ItemsSource = list;
            backEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            OpenOverlay(backCard, Get<Button>("BackClose"));
        }

        void OnBackupButton(object sender, RoutedEventArgs e)
        {
            FrameworkElement b = e.OriginalSource as FrameworkElement;
            Backup backup = b == null ? null : b.DataContext as Backup;
            if (backup == null) return;
            string text = HostsStore.ReadBackup(backup.Path);
            CloseOverlay();
            if (text == CurrentText()) ShowStatus("That backup is the same as the current file.");
            else Replace(text);
        }

        // ---------- Dialogs ----------

        void Ask(string title, string body, string yes, Action onYes, string alt, Action onAlt, string no)
        {
            askTitle.Text = title;
            askBody.Text = body;
            askYesBtn.Content = yes; askYes = onYes;
            askAltBtn.Content = alt; askAlt = onAlt;
            askAltBtn.Visibility = alt == null ? Visibility.Collapsed : Visibility.Visible;
            askNoBtn.Content = no;
            OpenOverlay(askCard, askYesBtn);
        }

        void OpenOverlay(Border card, UIElement focus)
        {
            foreach (Border c in new Border[] { editCard, askCard, backCard, aboutCard })
                c.Visibility = c == card ? Visibility.Visible : Visibility.Collapsed;
            overlay.Visibility = Visibility.Visible;
            main.IsEnabled = false; // keeps Tab inside the dialog
            window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { focus.Focus(); }));
        }

        void CloseOverlay()
        {
            overlay.Visibility = Visibility.Collapsed;
            main.IsEnabled = true;
            if (textMode) raw.Focus(); else rows.Focus();
        }

        // ---------- Keyboard ----------

        void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
            if (overlay.Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; }
                else if (e.Key == Key.Enter && editCard.Visibility == Visibility.Visible && e.OriginalSource is TextBox) { ApplyEditor(); e.Handled = true; }
                return;
            }
            if (ctrl && e.Key == Key.S) { if (IsDirty()) Save(null); e.Handled = true; return; }
            if (textMode) return;

            if (ctrl && e.Key == Key.N) { OpenEditor(null); e.Handled = true; }
            else if (ctrl && e.Key == Key.F) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.F5) { if (!IsDirty()) Load(); e.Handled = true; }
            else if (search.IsKeyboardFocused)
            {
                if (e.Key == Key.Escape) { search.Text = ""; e.Handled = true; }
            }
            else if (ctrl && e.Key == Key.Z) { Undo(); e.Handled = true; }
            else if (rows.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (e.Key == Key.Delete) { Delete(Selected()); e.Handled = true; }
                else if (e.Key == Key.Space) { Toggle(Selected()); e.Handled = true; }
                else if (e.Key == Key.Enter && rows.SelectedItem != null) { OpenEditor((HostLine)rows.SelectedItem); e.Handled = true; }
            }
        }

        // ---------- Theme ----------

        string ThemeFile { get { return Path.Combine(dataFolder, "theme.txt"); } }

        bool ReadThemeChoice()
        {
            try { if (File.Exists(ThemeFile)) return File.ReadAllText(ThemeFile).Trim() == "dark"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return v is int && (int)v == 0;
        }

        void SaveThemeChoice()
        {
            try { Directory.CreateDirectory(dataFolder); File.WriteAllText(ThemeFile, dark ? "dark" : "light"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void SetTheme(bool useDark)
        {
            dark = useDark;
            //               light      dark
            Paint("Surface", "#FFFFFF", "#182033");
            Paint("Raised",  "#FFFFFF", "#27314A");
            Paint("Soft",    "#EDF1F9", "#232D45");
            Paint("Button",  "#EDF1F9", "#3C4A6B");
            Paint("Tab",     "#FFFFFF", "#3C4A6B");
            Paint("Pick",    "#E1E9FF", "#2B3A66");
            Paint("Line",    "#C3CCDD", "#475472");
            Paint("Off",     "#A9B4C8", "#56637F");
            Paint("Ink",     "#17203A", "#EAEEF8");
            Paint("Muted",   "#55617B", "#A3AFC8");
            Paint("Side",    "#2347C5", "#1D3483");
            Paint("Accent",  "#2347C5", "#8FAAFF");
            Paint("OnAccent","#FFFFFF", "#101A38");
            Paint("Red",     "#BF2545", "#FF8FA3");
            themeBtn.Content = dark ? "Light mode" : "Dark mode";
        }

        void Paint(string key, string light, string darkColor)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColor : light));
            b.Freeze();
            window.Resources[key] = b;
        }
    }
}

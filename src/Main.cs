using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Threading;

namespace Unbusters
{
public static class Program
{
    [STAThread]
    public static void Main()
    {
        using (var gate = new Mutex(false, @"Local\PhoneUnbustersTicketDesk"))
        {
            bool entered;
            try
            {
                entered = gate.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                entered = true;
            }
            if (!entered)
            {
                MessageBox.Show("Phone Unbusters is already running.");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Ui.Safe(delegate {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        "Phone Unbusters");
                using (var store = new Store(Path.Combine(root, "tickets.sqlite3"))) using (
                    var app = new Desk(store, root)) Application.Run(app);
            });
        }
    }
}
public sealed class Desk : Form
{
    readonly Store db;
    readonly string root;
    readonly InboxScanner scanner = new InboxScanner();
    readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
    readonly DataGridView active = Ui.Grid(), drafts = Ui.Grid(), library = Ui.Grid();
    readonly TextBox search = new TextBox { Width = 210 }, folder = new TextBox(), endpoint = new TextBox(),
                     model = new TextBox(), key = new TextBox { UseSystemPasswordChar = true };
    readonly Label status = Ui.Label(""), activePage = Ui.Label(""), closedPage = Ui.Label(""),
                   draftPage = Ui.Label("");
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 4000 };
    bool scanning, processing, configuring;
    int activeOffset, closedOffset, draftOffset;
    const int PageSize = 30;
    public Desk(Store db, string root)
    {
        this.db = db;
        this.root = root;
        Ui.Window(this, "Phone Unbusters | Ticket desk", 1100, 690);
        Padding = new Padding(18);
        db.Run("UPDATE tickets SET state='Needs review' WHERE state='Processing'");
        scanner.Reset(db.Get("folder", ""));
        var header = new Panel { Dock = DockStyle.Top, Height = 57 };
        header.Controls.Add(new Label { Text = "Ticket desk", AutoSize = true,
                                        Font = new Font("Segoe UI Semibold", 22), ForeColor = Ui.Ink });
        var design = Ui.Button("Design form", DesignForm);
        design.Dock = DockStyle.Right;
        header.Controls.Add(design);
        status.Dock = DockStyle.Bottom;
        status.BackColor = Ui.Mint;
        status.AutoEllipsis = true;
        status.AutoSize = false;
        status.Height = 32;
        Controls.Add(tabs);
        Controls.Add(status);
        Controls.Add(header);
        ActiveTab();
        DraftTab();
        LibraryTab();
        SettingsTab();
        tabs.SelectedIndex = 0;
        tabs.SelectedIndexChanged += (s, e) => Ui.Safe(RefreshLists);
        FormClosing += (s, e) =>
        {
            if (processing || configuring || scanning)
            {
                e.Cancel = true;
                Tell("Please wait for the current operation to finish.");
            }
        };
        timer.Tick += async (s, e) => await Scan();
        Shown += (s, e) =>
        {
            RefreshLists();
            Tell("Local workspace  |  " + root);
            timer.Start();
        };
        FormClosed += (s, e) => timer.Dispose();
    }
    void Tell(string s)
    {
        status.Text = "  " + s;
    }
    TabPage Tab(string title, Control content, Control toolbar = null)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(9) };
        page.Controls.Add(content);
        if (toolbar != null)
            page.Controls.Add(toolbar);
        tabs.TabPages.Add(page);
        return page;
    }
    void ActiveTab()
    {
        var bar = Ui.Bar();
        bar.Controls.Add(Ui.Button("New ticket",
                                   () =>
                                   {
                                       int id = db.New("Manual entry", "", "Draft");
                                       Open(id);
                                   },
                                   true));
        bar.Controls.Add(Ui.Button("Edit ticket", () => Open(ActiveId())));
        bar.Controls.Add(
            Ui.Button("Close ticket", () =>
                                      {
                                          var id = ActiveId();
                                          if (Ui.Confirm("Close ticket #" + id + " and move it to the library?"))
                                          {
                                              db.Run("UPDATE tickets SET state='Closed' WHERE id=" + id);
                                              RefreshLists();
                                          }
                                      }));
        bar.Controls.Add(Ui.Button("Delete", () => Delete(ActiveId())));
        Pager(bar, activePage, d => activeOffset += d);
        active.SelectionMode = DataGridViewSelectionMode.CellSelect;
        active.CellDoubleClick += (s, e) =>
        {
            if (e.ColumnIndex > 0)
                Ui.Safe(() => Open((int)active.Columns[e.ColumnIndex].Tag));
        };
        Tab("Active tickets", active, bar);
    }
    void DraftTab()
    {
        var bar = Ui.Bar();
        bar.Controls.Add(Ui.Button("Import .txt", Import));
        bar.Controls.Add(Ui.Button("Prepare AI draft", () => Prepare(), true));
        bar.Controls.Add(Ui.Button("Review manually", () => Open(RowId(drafts))));
        bar.Controls.Add(Ui.Button("Delete", () => Delete(RowId(drafts))));
        Pager(bar, draftPage, d => draftOffset += d);
        ListColumns(drafts);
        drafts.CellDoubleClick += (s, e) =>
        {
            if (e.RowIndex >= 0)
                Ui.Safe(() => Open(RowId(drafts)));
        };
        Tab("Inbox & drafts", drafts, bar);
    }
    void LibraryTab()
    {
        var bar = Ui.Bar();
        bar.Controls.Add(Ui.Label("Search"));
        bar.Controls.Add(search);
        bar.Controls.Add(Ui.Button("View ticket", () => Open(RowId(library))));
        bar.Controls.Add(Ui.Button("Delete", () => Delete(RowId(library))));
        Pager(bar, closedPage, d => closedOffset += d);
        search.TextChanged += (s, e) =>
        {
            closedOffset = 0;
            Ui.Safe(RefreshLists);
        };
        ListColumns(library);
        library.CellDoubleClick += (s, e) =>
        {
            if (e.RowIndex >= 0)
                Ui.Safe(() => Open(RowId(library)));
        };
        Tab("Closed library", library, bar);
    }
    void Pager(FlowLayoutPanel bar, Label label, Action<int> move)
    {
        bar.Controls.Add(Ui.Button("Previous", () =>
                                               {
                                                   move(-PageSize);
                                                   RefreshLists();
                                               }));
        bar.Controls.Add(label);
        bar.Controls.Add(Ui.Button("Next", () =>
                                           {
                                               move(PageSize);
                                               RefreshLists();
                                           }));
    }
    void ListColumns(DataGridView g)
    {
        foreach (var h in new[] { "Ticket", "Status", "Source", "Created", "Details" })
            g.Columns.Add(h, h);
        g.Columns[0].Width = 72;
        g.Columns[1].Width = 115;
        g.Columns[2].Width = 175;
        g.Columns[3].Width = 150;
        g.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
    }
    void SettingsTab()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var form = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true,
                                          Padding = new Padding(12) };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(form);
        Action<string, Control> add = (title, control) =>
        {
            form.Controls.Add(Ui.Label(title));
            control.Dock = DockStyle.Top;
            form.Controls.Add(control);
        };
        folder.ReadOnly = true;
        folder.Text = scanner.Folder;
        add("Transcript inbox folder", folder);
        var folders = Ui.Bar();
        folders.Controls.Add(Ui.Button("Choose folder", () => ChangeFolder()));
        folders.Controls.Add(Ui.Button("Disconnect", () =>
                                                     {
                                                         if (scanning || configuring)
                                                             throw new IOException(
                                                                 "Please try again after the scan.");
                                                         db.Set("folder", "");
                                                         scanner.Reset("");
                                                         folder.Clear();
                                                         Tell("Inbox disconnected.");
                                                     }));
        form.Controls.Add(folders);
        folders.Controls.Add(Ui.Button("Open folder", () =>
                                                      {
                                                          if (!Directory.Exists(scanner.Folder))
                                                              throw new DirectoryNotFoundException(
                                                                  "Choose an accessible inbox folder first.");
                                                          System.Diagnostics.Process.Start(
                                                              "explorer.exe", "\"" + scanner.Folder + "\"");
                                                      }));
        form.Controls.Add(
            Ui.Label("Manage sharing and access in Windows or OneDrive. The app only reads transcript files."));
        endpoint.Text = db.Get("endpoint", Ai.DefaultEndpoint);
        model.Text = db.Get("model", "gpt-4o-mini");
        var keyfile = Path.Combine(root, "provider.key");
        if (File.Exists(keyfile))
        {
            try
            {
                key.Text = Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(File.ReadAllBytes(keyfile), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException)
            {
                Tell("Enter the provider key again for this Windows account.");
            }
        }
        add("AI endpoint (OpenAI-compatible chat completions)", endpoint);
        add("Model", model);
        add("API key", key);
        form.Controls.Add(Ui.Button("Save AI settings", () => SaveProvider(keyfile), true));
        form.Controls.Add(Ui.Label("Local database   " + Path.Combine(root, "tickets.sqlite3")));
        var backup = Ui.Bar();
        backup.Controls.Add(Ui.Button("Back up database", Backup));
        backup.Controls.Add(Ui.Button("Restore backup", Restore));
        form.Controls.Add(backup);
        Tab("Settings", scroll);
    }
    void SaveProvider(string path)
    {
        Uri uri;
        if (!Uri.TryCreate(endpoint.Text.Trim(), UriKind.Absolute, out uri) ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) || model.Text.Trim() == "")
            throw new ArgumentException("Enter an HTTPS endpoint (or HTTP on localhost) and a model name.");
        var temp = path + ".new";
        File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Text.Trim()), null,
                                                       DataProtectionScope.CurrentUser));
        if (File.Exists(path))
            File.Replace(temp, path, null);
        else
            File.Move(temp, path);
        db.Transaction(() =>
                       {
                           db.Set("endpoint", uri.AbsoluteUri);
                           db.Set("model", model.Text.Trim());
                       });
        Tell("AI settings saved for this Windows user.");
    }
    async void ChangeFolder()
    {
        if (scanning || configuring)
        {
            Tell("Please try again after the current scan.");
            return;
        }
        using (var pick = new FolderBrowserDialog {
            Description = "Select the synced transcript inbox. Existing files are skipped on first connection.",
            ShowNewFolderButton = false
        })
        {
            if (pick.ShowDialog(this) != DialogResult.OK)
                return;
            var path = pick.SelectedPath;
            if (string.Equals(path, scanner.Folder, StringComparison.OrdinalIgnoreCase))
                return;
            configuring = true;
            try
            {
                var baseline = await Task.Run(
                    () => Directory.GetFiles(path, "*.txt").Select(f => Transcript.Read(f).Hash).ToArray());
                db.Transaction(() =>
                               {
                                   foreach (var h in baseline)
                                       db.Run("INSERT OR IGNORE INTO imports VALUES(" + Store.Q(h) + ",0)");
                                   db.Set("folder", path);
                               });
                scanner.Reset(path);
                folder.Text = path;
                Tell("Inbox connected. Future transcripts will appear in Inbox & drafts.");
            }
            catch (Exception ex)
            {
                Tell("Folder connection failed: " + ex.Message);
            }
            finally
            {
                configuring = false;
            }
        }
    }
    async Task Scan()
    {
        if (scanning || configuring || scanner.Folder == "")
            return;
        scanning = true;
        try
        {
            var batch = await Task.Run(() => scanner.Scan());
            int added = 0;
            foreach (var t in batch)
            {
                if (db.Import(t.Hash, t.Name, t.Text, false))
                    added++;
                scanner.Acknowledge(t);
            }
            if (added > 0)
            {
                RefreshLists();
                Tell(added + " new transcript(s) ready.");
            }
            if (scanner.LastIssue != "")
                Tell("Inbox: " + scanner.LastIssue);
        }
        catch (Exception ex)
        {
            Tell("Inbox unavailable: " + ex.Message);
        }
        finally
        {
            scanning = false;
        }
    }
    void Import()
    {
        using (var picker = new OpenFileDialog { Filter = "Text transcripts (*.txt)|*.txt" })
        {
            if (picker.ShowDialog(this) != DialogResult.OK)
                return;
            var t = Transcript.Read(picker.FileName);
            Tell(db.Import(t.Hash, t.Name, t.Text, true) ? "Transcript ready."
                                                         : "This transcript has already been imported.");
            RefreshLists();
        }
    }
    async void Prepare()
    {
        if (processing)
            return;
        try
        {
            var t = db.Load(RowId(drafts));
            if (t.State != "Ready" && t.State != "Needs review")
                throw new InvalidOperationException("Open the existing draft to edit it.");
            if (t.State == "Needs review" &&
                !Ui.Confirm("Send this transcript again? The previous request may have reached the provider."))
                return;
            string url = db.Get("endpoint", Ai.DefaultEndpoint), chosenModel = db.Get("model", "gpt-4o-mini");
            string savedKey = "", path = Path.Combine(root, "provider.key");
            if (File.Exists(path))
                savedKey = Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
            if (new Uri(url).Host == "api.openai.com" && savedKey == "")
                throw new InvalidOperationException("Enter and save your API key in Settings first.");
            if (t.State == "Ready")
                t.Fields = db.Form;
            db.Save(t, "Processing");
            processing = true;
            RefreshLists();
            Tell("Preparing ticket #" + t.Id + "...");
            try
            {
                t.Answers = await Ai.Extract(t, url, savedKey, chosenModel);
                db.Save(t, "Draft");
            }
            catch (Exception)
            {
                db.Save(t, "Needs review");
                throw;
            }
            Tell("Draft ready for review.");
            Open(t.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Prepare draft");
        }
        finally
        {
            processing = false;
            RefreshLists();
        }
    }
    int ActiveId()
    {
        if (active.CurrentCell == null || active.CurrentCell.ColumnIndex < 1)
            throw new ArgumentException("Select a cell in a ticket column.");
        return (int)active.Columns[active.CurrentCell.ColumnIndex].Tag;
    }
    int RowId(DataGridView grid)
    {
        if (grid.CurrentRow == null)
            throw new ArgumentException("Select a ticket first.");
        return (int)grid.CurrentRow.Tag;
    }
    void Open(int id)
    {
        var t = db.Load(id);
        if (t.State == "Processing")
            throw new InvalidOperationException("This draft is processing.");
        if (t.State == "Ready")
            t.Fields = db.Form;
        using (var dialog = new Review(db, t)) dialog.ShowDialog(this);
        RefreshLists();
    }
    void Delete(int id)
    {
        var t = db.Load(id);
        if (t.State == "Processing")
            throw new InvalidOperationException("This draft is processing.");
        if (Ui.Confirm("Permanently delete ticket #" + id + " and its local transcript?"))
        {
            db.Run("DELETE FROM tickets WHERE id=" + id);
            RefreshLists();
        }
    }
    void DesignForm()
    {
        using (var d = new Designer(db.Form)) if (d.ShowDialog(this) == DialogResult.OK)
        {
            db.Set("form", Json.Encode(d.Result));
            RefreshLists();
            Tell("Form saved.");
        }
    }
    List<string[]> Page(string where,ref int offset,Label label)
    {
        int count=int.Parse(db.Run("SELECT COUNT(*) FROM tickets WHERE "+where)[0][0]);
        offset = Math.Max(0, Math.Min(offset, Math.Max(0, (count - 1) / PageSize * PageSize)));
        label.Text =
            count == 0 ? "0 tickets" : (offset + 1) + "-" + Math.Min(offset + PageSize, count) + " of " + count;
        return db.Run("SELECT id,state,source,created,fields,answers FROM tickets WHERE "+where+" ORDER BY id DESC LIMIT "+PageSize+" OFFSET "+offset);
    }
    void RefreshLists()
    {
        if (tabs.SelectedIndex == 0)
        {
            var page = Page("state='Active'", ref activeOffset, activePage);
            var fields = db.Form.ToList();
            active.Columns.Clear();
            active.Rows.Clear();
            active.Columns.Add("field", "Form field");
            active.Columns[0].Width = 185;
            active.Columns[0].Frozen = true;
            var values = new List<Dictionary<string, string>>();
            foreach (var r in page)
            {
                int col = active.Columns.Add("t" + r[0], "Ticket #" + r[0]);
                active.Columns[col].Width = 210;
                active.Columns[col].Tag = int.Parse(r[0]);
                foreach (var f in Json.Read<Field[]>(r[4]))
                    if (!fields.Any(v => v.Id == f.Id))
                        fields.Add(f);
                values.Add(Json.Read<Dictionary<string, string>>(r[5]));
            }
            foreach (DataGridViewColumn col in active.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            foreach (var f in fields)
            {
                var cells = new List<string> { f.Label };
                foreach (var v in values)
                {
                    string ans;
                    v.TryGetValue(f.Id, out ans);
                    cells.Add(ans);
                }
                active.Rows.Add(cells.ToArray());
            }
            if (active.Columns.Count > 1 && active.Rows.Count > 0)
                active.CurrentCell = active.Rows[0].Cells[1];
        }
        else if (tabs.SelectedIndex == 1)
            FillList(drafts,
                     Page("state IN ('Ready','Draft','Needs review','Processing')", ref draftOffset, draftPage));
        else if (tabs.SelectedIndex == 2)
        {
            string
                where = "state='Closed'";
            if (search.Text.Trim() != "")
                    where += " AND (instr(lower(searchtext),lower(" + Store.Q(search.Text.Trim()) + "))>0 OR CAST(id AS TEXT)=" + Store.Q(search.Text.Trim()) + ")";
            FillList(library,Page(where,ref closedOffset,closedPage));
        }
    }
    void FillList(DataGridView grid, List<string[]> page)
    {
        grid.Rows.Clear();
        foreach (var r in page)
        {
            var vals = Json.Read<Dictionary<string, string>>(r[5]);
            var detail = string.Join("  /  ", vals.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Take(3));
            grid.Rows[grid.Rows.Add("#" + r[0], r[1], r[2], r[3], detail)].Tag = int.Parse(r[0]);
        }
    }
    void Backup()
    {
        using (var pick = new SaveFileDialog { Filter = "SQLite backup|*.sqlite3",
                                               FileName = "ticket-backup-" +
                                                          DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".sqlite3" })
        {
            if (pick.ShowDialog(this) != DialogResult.OK)
                return;
            if (File.Exists(pick.FileName))
                throw new IOException("Choose a new backup filename.");
            db.Run("VACUUM INTO " + Store.Q(pick.FileName));
            Tell("Database backup saved.");
        }
    }
    void Restore()
    {
        if (processing || scanning || configuring)
            throw new IOException("Wait for the current operation to finish.");
        using (var pick = new OpenFileDialog { Filter = "SQLite backup|*.sqlite3" })
        {
            if (pick.ShowDialog(this) != DialogResult.OK ||
                !Ui.Confirm("Replace local tickets, import history and form with this backup?"))
                return;
            if (string.Equals(Path.GetFullPath(pick.FileName), Path.Combine(root, "tickets.sqlite3"),
                              StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a backup file.");
            db.RestoreFrom(pick.FileName);
            scanner.Reset(scanner.Folder);
            RefreshLists();
            Tell("Backup restored. Connection settings belong to this PC.");
        }
    }
}
}

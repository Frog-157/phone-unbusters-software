using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Globalization;

namespace Unbusters
{
public static class Ui
{
    public static Color Ink = Color.FromArgb(26, 39, 32), Green = Color.FromArgb(29, 94, 66),
                        Mint = Color.FromArgb(228, 241, 232);
    public static void Window(Form f, string title, int w, int h)
    {
        f.Text = title;
        f.Font = new Font("Segoe UI", 10);
        f.ForeColor = Ink;
        f.BackColor = Color.White;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.ClientSize = new Size(w, h);
        f.MinimumSize = new Size(640, 440);
    }
    public static Button Button(string text, Action action, bool primary = false)
    {
        var b = new Button { Text = text,
                             AutoSize = true,
                             Height = 34,
                             Padding = new Padding(9, 3, 9, 3),
                             FlatStyle = FlatStyle.Flat,
                             BackColor = primary ? Green : Color.White,
                             ForeColor = primary ? Color.White : Ink,
                             Margin = new Padding(0, 3, 8, 3) };
        b.FlatAppearance.BorderColor = Ink;
        b.Click += (s, e) => Safe(action);
        return b;
    }
    public static void Safe(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Phone Unbusters", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    public static FlowLayoutPanel Bar()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true,
                                     Padding = new Padding(3, 4, 3, 4), BackColor = Color.White };
    }
    public static DataGridView Grid(bool edit = false)
    {
        var g = new DataGridView { Dock = DockStyle.Fill,
                                   BackgroundColor = Color.White,
                                   BorderStyle = BorderStyle.FixedSingle,
                                   GridColor = Color.FromArgb(141, 157, 145),
                                   RowHeadersVisible = false,
                                   ReadOnly = !edit,
                                   AllowUserToAddRows = false,
                                   AllowUserToDeleteRows = false,
                                   EnableHeadersVisualStyles = false,
                                   MultiSelect = false,
                                   SelectionMode = edit ? DataGridViewSelectionMode.CellSelect
                                                        : DataGridViewSelectionMode.FullRowSelect };
        g.ColumnHeadersDefaultCellStyle.BackColor = Mint;
        g.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
        g.ColumnHeadersHeight = 36;
        g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(190, 218, 199);
        g.DefaultCellStyle.SelectionForeColor = Ink;
        g.RowTemplate.Height = 32;
        return g;
    }
    public static Label Label(string text)
    {
        return new Label { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 4), ForeColor = Ink };
    }
    public static bool Confirm(string text)
    {
        return MessageBox.Show(text, "Phone Unbusters", MessageBoxButtons.YesNo, MessageBoxIcon.Question) ==
               DialogResult.Yes;
    }
}
public sealed class Designer : Form
{
    DataGridView g = Ui.Grid(true);
    public Field[] Result;
    public Designer(Field[] fields)
    {
        Ui.Window(this, "Design ticket form", 850, 510);
        Padding = new Padding(18);
        g.Columns.Add("label", "Field label");
        var format = new DataGridViewComboBoxColumn { Name = "format", HeaderText = "Format" };
        format.Items.AddRange(Ai.Formats);
        g.Columns.Add(format);
        g.Columns.Add("question", "Question for AI (optional)");
        g.Columns[0].Width = 200;
        g.Columns[1].Width = 135;
        g.Columns[2].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        foreach (DataGridViewColumn col in g.Columns)
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
        foreach (var f in fields)
            Add(f);
        var bar = Ui.Bar();
        bar.Controls.Add(Ui.Button("Add field", () => Add(Field.New(""))));
        bar.Controls.Add(Ui.Button("Move up", () => MoveField(-1)));
        bar.Controls.Add(Ui.Button("Move down", () => MoveField(1)));
        bar.Controls.Add(Ui.Button("Remove field", () =>
                                                   {
                                                       if (g.CurrentRow != null)
                                                           g.Rows.RemoveAt(g.CurrentRow.Index);
                                                   }));
        bar.Controls.Add(Ui.Button("Save form", Save, true));
        Controls.Add(g);
        Controls.Add(bar);
        var note = Ui.Label("Field order sets the AI answer order. Existing drafts keep their original form.");
        note.Dock = DockStyle.Top;
        Controls.Add(note);
    }
    void Add(Field f)
    {
        int i = g.Rows.Add(f.Label, f.Format, f.Question);
        g.Rows[i].Tag = f.Id;
        g.CurrentCell = g.Rows[i].Cells[0];
    }
    void MoveField(int d)
    {
        g.EndEdit();
        if (g.CurrentRow == null)
            return;
        int i = g.CurrentRow.Index, j = i + d;
        if (j < 0 || j >= g.Rows.Count)
            return;
        var row = g.Rows[i];
        g.Rows.RemoveAt(i);
        g.Rows.Insert(j, row);
        g.CurrentCell = row.Cells[0];
    }
    void Save()
    {
        g.EndEdit();
        Result =
            g.Rows.Cast<DataGridViewRow>()
                .Select(r => new Field { Id = (string)r.Tag, Label = Convert.ToString(r.Cells[0].Value).Trim(),
                                         Format = Convert.ToString(r.Cells[1].Value),
                                         Question = Convert.ToString(r.Cells[2].Value).Trim() })
                .ToArray();
        if (Result.Length == 0 || Result.Any(f => f.Label == "") ||
            Result.Select(f => f.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Result.Length)
            throw new ArgumentException("Give each field a unique label and keep at least one field.");
        DialogResult = DialogResult.OK;
    }
}
public sealed class Review : Form
{
    readonly Store store;
    readonly Ticket ticket;
    readonly Dictionary<string, Control> inputs = new Dictionary<string, Control>();
    public Review(Store store, Ticket t)
    {
        this.store = store;
        ticket = t;
        Ui.Window(this, "Ticket #" + t.Id + "  /  " + t.State, 920, 590);
        Padding = new Padding(15);
        var split =
            new SplitContainer { Dock = DockStyle.Fill, Width = 880, SplitterDistance = 340, BackColor = Ui.Mint };
        var transcript = new TextBox { Multiline = true,        ReadOnly = true,
                                       Dock = DockStyle.Fill,   ScrollBars = ScrollBars.Vertical,
                                       BackColor = Color.White, Text = t.Transcript };
        split.Panel1.Controls.Add(transcript);
        var caption = Ui.Label(t.Source ?? "Manual ticket");
        caption.Dock = DockStyle.Top;
        split.Panel1.Controls.Add(caption);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12, 0, 12, 8),
                                 BackColor = Color.White };
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true,
                                          AutoSizeMode = AutoSizeMode.GrowAndShrink };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(rows);
        split.Panel2.Controls.Add(scroll);
        foreach (var f in t.Fields)
        {
            string value;
            t.Answers.TryGetValue(f.Id, out value);
            Control input;
            if (f.Format == "Yes / No")
            {
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                combo.Items.AddRange(new[] { "", "Yes", "No" });
                if (!string.IsNullOrEmpty(value) && !combo.Items.Contains(value))
                    combo.Items.Add(value);
                combo.SelectedItem = value ?? "";
                input = combo;
            }
            else
            {
                var box = new TextBox { Text = value ?? "", Multiline = f.Format == "Long text", MaxLength = 0 };
                if (box.Multiline)
                {
                    box.Height = 72;
                    box.ScrollBars = ScrollBars.Vertical;
                }
                input = box;
            }
            input.Dock = DockStyle.Top;
            input.Enabled = t.State != "Closed";
            inputs.Add(f.Id, input);
            rows.Controls.Add(Ui.Label(f.Label + (f.Format == "Date" ? "  (yyyy-MM-dd)" : "")));
            rows.Controls.Add(input);
        }
        var actions = Ui.Bar();
        actions.Dock = DockStyle.Bottom;
        if (t.State != "Closed")
        {
            bool active = t.State == "Active";
            actions.Controls.Add(
                Ui.Button(active ? "Save changes" : "Save draft", () => Save(active ? "Active" : "Draft")));
            if (!active)
                actions.Controls.Add(Ui.Button("Approve ticket", () => Save("Active"), true));
        }
        actions.Controls.Add(Ui.Button("Dismiss", () => Close()));
        Controls.Add(split);
        Controls.Add(actions);
    }
    void Save(string state)
    {
        var answers = new Dictionary<string, string>();
        foreach (var f in ticket.Fields)
        {
            var v = inputs[f.Id].Text.Trim();
            decimal number;
            DateTime date;
            if (v != "" && state == "Active" &&
                ((f.Format == "Number" &&
                  !decimal.TryParse(v, NumberStyles.Number, CultureInfo.CurrentCulture, out number) &&
                  !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out number)) ||
                 (f.Format == "Date" && !DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                                                DateTimeStyles.None, out date)) ||
                 (f.Format == "Yes / No" && v != "Yes" && v != "No")))
                throw new FormatException("Check the " + f.Format + " value for " + f.Label + ".");
            answers[f.Id] = v == "" ? null : v;
        }
        ticket.Answers = answers;
        store.Save(ticket, state);
        DialogResult = DialogResult.OK;
    }
}
}

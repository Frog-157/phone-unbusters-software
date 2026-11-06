using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace Unbusters
{
public class Field
{
    public string Id { get; set; }
    public string Label { get; set; }
    public string Format { get; set; }
    public string Question { get; set; }
    public static Field New(string label)
    {
        return new Field { Id = Guid.NewGuid().ToString("N"), Label = label, Format = "Text", Question = "" };
    }
}
public class Ticket
{
    public int Id;
    public string State, Source, Transcript, Created;
    public Field[] Fields;
    public Dictionary<string, string> Answers;
}
public static class Json
{
    static JavaScriptSerializer Codec()
    {
        return new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    }
    public static string Encode(object o)
    {
        return Codec().Serialize(o);
    }
    public static T Read<T>(string s)
    {
        return Codec().Deserialize<T>(s);
    }
}
public sealed class Store : IDisposable
{
    IntPtr db;
    const string Lib = "winsqlite3.dll";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Callback(IntPtr context, int count, IntPtr values, IntPtr names);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_open(byte[] path, out IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr handle, byte[] sql, Callback callback, IntPtr context, out IntPtr error);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    static extern void sqlite3_free(IntPtr p);
    static byte[] Utf(string s)
    {
        return Encoding.UTF8.GetBytes(s + "\0");
    }
    static string ReadUtf(IntPtr p)
    {
        if (p == IntPtr.Zero)
            return null;
        int length = 0;
        while (Marshal.ReadByte(p, length) != 0)
            length++;
        var bytes = new byte[length];
        Marshal.Copy(p, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }
    public static string Q(string value)
    {
        return value == null ? "NULL" : "'" + value.Replace("\0", "").Replace("'", "''") + "'";
    }
    public Store(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (sqlite3_open(Utf(path), out db) != 0)
            throw new IOException("Could not open the local database.");
        Run(@"PRAGMA busy_timeout=5000;
          CREATE TABLE IF NOT EXISTS settings(k TEXT PRIMARY KEY,v TEXT);
          CREATE TABLE IF NOT EXISTS imports(hash TEXT PRIMARY KEY, processed INTEGER);
          CREATE TABLE IF NOT EXISTS tickets(id INTEGER PRIMARY KEY AUTOINCREMENT,state TEXT NOT NULL,
          source TEXT, transcript TEXT, fields TEXT NOT NULL, answers TEXT NOT NULL, created TEXT NOT NULL, searchtext TEXT);
          CREATE INDEX IF NOT EXISTS ticket_state ON tickets(state,id);");
        if (Get("form", null) == null)
            Set("form",
                Json.Encode(new[] { Field.New("Client name"), Field.New("Contact"), Field.New("Request") }));
    }
    public List<string[]> Run(string sql)
    {
        var result = new List<string[]>();
        Callback row = delegate(IntPtr ctx, int n, IntPtr vals, IntPtr names)
        {
            var cells = new string[n];
            for (int i = 0; i < n; i++)
                cells[i] = ReadUtf(Marshal.ReadIntPtr(vals, i * IntPtr.Size));
            result.Add(cells);
            return 0;
        };
        IntPtr err;
        if (sqlite3_exec(db, Utf(sql), row, IntPtr.Zero, out err) != 0)
        {
            string message = ReadUtf(err);
            sqlite3_free(err);
            throw new IOException(message);
        }
        return result;
    }
    public void Transaction(Action action)
    {
        Run("BEGIN IMMEDIATE");
        try
        {
            action();
            Run("COMMIT");
        }
        catch
        {
            Run("ROLLBACK");
            throw;
        }
    }
    public string Get(string k, string fallback)
    {
        var r = Run("SELECT v FROM settings WHERE k=" + Q(k));
        return r.Count == 0 ? fallback : r[0][0];
    }
    public void Set(string k, string v)
    {
        Run("INSERT OR REPLACE INTO settings VALUES(" + Q(k) + "," + Q(v) + ")");
    }
    public Field[] Form
    {
        get {
            return Json.Read<Field[]>(Get("form", "[]"));
        }
    }
    public int New(string source, string transcript, string state)
    {
        Run("INSERT INTO tickets(state,source,transcript,fields,answers,created) VALUES(" + Q(state) + "," +
            Q(source) + "," + Q(transcript) + "," + Q(Get("form", "[]")) + ",'{}'," +
            Q(DateTime.Now.ToString("yyyy-MM-dd HH:mm")) + ")");
        return int.Parse(Run("SELECT last_insert_rowid()") [0][0]);
    }
    public Ticket Load(int id)
    {
        var r = Run("SELECT state,source,transcript,fields,answers,created FROM tickets WHERE id=" + id).Single();
        return new Ticket { Id = id,
                            State = r[0],
                            Source = r[1],
                            Transcript = r[2],
                            Fields = Json.Read<Field[]>(r[3]),
                            Answers = Json.Read<Dictionary<string, string>>(r[4]),
                            Created = r[5] };
    }
    public void Save(Ticket t, string state)
    {
        Run("UPDATE tickets SET state=" + Q(state) + ",fields=" + Q(Json.Encode(t.Fields)) +
            ", answers=" + Q(Json.Encode(t.Answers)) + ",searchtext=" + Q(string.Join("\n", t.Answers.Values)) +
            " WHERE id=" + t.Id);
        t.State = state;
    }
    public bool Import(string hash, string name, string content, bool manual)
    {
        bool added = false;
        Transaction(delegate {
            var known = Run("SELECT processed FROM imports WHERE hash=" + Q(hash));
            if (known.Count > 0 && (!manual || known[0][0] == "1"))
                return;
            New(name, content, "Ready");
            Run("INSERT OR REPLACE INTO imports VALUES(" + Q(hash) + ",1)");
            added = true;
        });
        return added;
    }
    public void RestoreFrom(string path)
    {
        Run("ATTACH DATABASE " + Q(path) + " AS archive");
        try
        {
            if (Run("PRAGMA archive.integrity_check") [0][0] != "ok")
                throw new IOException("Invalid backup.");
            var form = Json.Read<Field[]>(Run("SELECT v FROM archive.settings WHERE k='form'").Single()[0]);
            if (form.Length == 0)
                throw new IOException("Missing form.");
            Transaction(() =>
                        {
                            Run("DELETE FROM tickets; INSERT INTO tickets SELECT * FROM archive.tickets; DELETE " +
                                "FROM imports; INSERT INTO imports SELECT * FROM archive.imports; UPDATE " +
                                "tickets SET state='Needs review' WHERE state='Processing'");
                            Set("form", Json.Encode(form));
                        });
        }
        finally
        {
            Run("DETACH DATABASE archive");
        }
    }
    public void Dispose()
    {
        if (db != IntPtr.Zero)
        {
            sqlite3_close(db);
            db = IntPtr.Zero;
        }
    }
}
}

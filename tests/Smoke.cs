using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using Unbusters;

public class Smoke
{
    static void Check(bool ok, string label)
    {
        if (!ok)
            throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    [STAThread]
    public static void Main(string[] args)
    {
        string root = args[0], path = Path.Combine(root, "local.sqlite3"),
               backup = Path.Combine(root, "backup.sqlite3");
        int id;
        using (var store = new Store(path))
        {
            var f = new[] { Field.New("Client"), Field.New("Problem"), Field.New("Quote") };
            f[2].Format = "Number";
            store.Set("form", Json.Encode(f));
            var source = Path.Combine(root, "call.txt");
            File.WriteAllText(source, "Martha's screen cracked, touch works.");
            var scanner = new InboxScanner();
            scanner.Reset(root);
            Check(scanner.Scan().Count == 0, "wait for a stable file");
            var transcript = scanner.Scan().Single();
            Check(store.Import(transcript.Hash, transcript.Name, transcript.Text, false), "new file queued");
            scanner.Acknowledge(transcript);
            Check(scanner.Scan().Count == 0 && !store.Import(transcript.Hash, "rename.txt", transcript.Text, true),
                  "content deduplicated");
            id = int.Parse(store.Run("SELECT id FROM tickets").Single()[0]);
            var t = store.Load(id);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server=Task.Run(delegate {
                using(var socket=listener.AcceptTcpClient())using(var stream=socket.GetStream())using(var reader=new StreamReader(stream,Encoding.UTF8,false,4096,true)){
                    int length=0;string line;
                    while(!string.IsNullOrEmpty(line=reader.ReadLine()))if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(line.Split(':')[1]);
                    var chars=new char[length];reader.ReadBlock(chars,0,length);var body=new string(chars);
                    Check(body.Contains("Quote")&&body.Contains("screen cracked"),"all questions and transcript in one request");
                    var response=Json.Encode(new{choices=new[]{new{finish_reason="stop",message=new{content="{\"answers\":[\"Martha O'Brien\",\"Cracked, touch works\",null]}"}}}});
                    byte[] payload=Encoding.UTF8.GetBytes(response),header=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "+payload.Length+"\r\nConnection: close\r\n\r\n");
                    stream.Write(header,0,header.Length);stream.Write(payload,0,payload.Length);
        }
    });
    try
    {
        t.Answers = Ai.Extract(t, "http://127.0.0.1:" + port + "/v1/chat/completions", "", "mock")
                        .GetAwaiter()
                        .GetResult();
        server.GetAwaiter().GetResult();
    }
    finally
    {
        listener.Stop();
    }
    Check(t.Answers[f[1].Id] == "Cracked, touch works" && t.Answers[f[2].Id] == null,
          "map comma and null by position");
    bool rejected = false;
    try
    {
        Ai.Parse(f, "{\"answers\":[1]}");
    }
    catch (FormatException)
    {
        rejected = true;
    }
    Check(rejected, "mismatched array rejected");
    store.Save(t, "Draft");
    store.Set("form", Json.Encode(new[] { f[2], Field.New("Reference"), f[0] }));
    Check(store.Load(id).Fields[1].Id == f[1].Id, "old draft keeps its saved field order");
    store.Save(t, "Active");
    using (var desk = new Desk(store, root))
    {
        var tabs = desk.Controls.OfType<TabControl>().Single();
        var handle = tabs.Handle;
        tabs.SelectedIndex = 0;
        var refresh = typeof(Desk).GetMethod("RefreshLists", System.Reflection.BindingFlags.Instance |
                                                                 System.Reflection.BindingFlags.NonPublic);
        refresh.Invoke(desk, null);
        var grid = tabs.TabPages[0].Controls.OfType<DataGridView>().Single();
        Check(grid.Columns.Count == 2 && grid.Rows.Count == 4,
              "active grid pivots by ticket and retains historical field");
        using (var review = new Review(store, t))
            Check(review.Controls.Count > 0, "native review form constructs");
        using (var designer = new Designer(store.Form))
            Check(designer.Controls.Count > 0, "native form designer constructs");
        store.Save(t, "Closed");
        tabs.SelectedIndex = 2;
        refresh.Invoke(desk, null);
        Check(tabs.TabPages[2].Controls.OfType<DataGridView>().Single().Rows.Count == 1,
              "closed ticket visible in library");
    }
    Check(store.Run("SELECT id FROM tickets WHERE instr(lower(searchtext),lower('O''Brien'))>0").Count == 1,
          "client name searchable");
    store.Run("VACUUM INTO " + Store.Q(backup));
    store.Run("DELETE FROM tickets");
    store.Set("folder", "user-selected-inbox");
    store.RestoreFrom(backup);
    Check(store.Load(id).State == "Closed" && store.Get("folder", "") == "user-selected-inbox",
          "restore recovers tickets and keeps this PC's configuration");
}
using (var restored = new Store(backup))
{
    Check(restored.Load(id).State == "Closed", "backup reopens with persisted ticket");
}
}
}

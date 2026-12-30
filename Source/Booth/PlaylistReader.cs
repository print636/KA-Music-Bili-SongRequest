using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using A=System.Windows.Automation.AutomationElement;
namespace KADesk;

internal sealed record ListName(string Id,string Name,int Count);
internal sealed record ImportPreview(string[] Lines,int Ignored,bool Partial);
internal static class PlaylistReader {
    public static string DefaultPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"kugou","kugou-player.db");
    public static ImportPreview Prepare(IEnumerable<Song> songs,bool partial=false){
        var seen=new HashSet<string>();var selected=new List<string>();int ignored=0;
        foreach(var song in songs){
            var title=Line.Clean(song.Title,120);var artist=Line.Clean(song.Artist,120);
            // Preserve the field boundary for scoring. Only the KA search box needs a space.
            string word=artist==""?title:title+"｜"+artist;
            if(word.Length>60||word.Contains("://")||title.IndexOfAny(['|','｜'])>=0||artist.IndexOfAny(['|','｜'])>=0||
               Line.Norm(title)==""||!seen.Add(song.Key)){ignored++;continue;}
            if(selected.Count>=300){partial=true;ignored++;continue;}
            selected.Add(word);
        }
        return new(selected.ToArray(),ignored,partial);
    }
    // Return only the close policy bit. Do not read the settings blob into this process.
    internal static bool MinimizesToTray(){
        using var db=new Metadata(DefaultPath);
        return db.Read("SELECT 'tray','','' FROM kv_store WHERE scope='settings' AND key='app' "+
            "AND json_valid(value) AND json_type(value,'$.CloseBehavior')='integer' "+
            "AND json_extract(value,'$.CloseBehavior')=1 LIMIT 1",(_,_,_)=>true).Count==1;
    }
    public static ListName[] Lists(string path){
        using var db=new Metadata(path);
        return db.Read("SELECT p.id,substr(p.name,1,100),count(pt.track_id) FROM playlists p LEFT JOIN playlist_tracks pt ON pt.playlist_id=p.id GROUP BY p.id ORDER BY p.id LIMIT 1001",
            (id,name,n)=>new ListName(id,Line.Clean(name,100),int.TryParse(n,out int count)?count:0)).ToArray();
    }
    public static ImportPreview Playlist(string path,string id){
        if(!long.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out long key)||key<1)throw new InvalidDataException("请选择有效歌单");
        using var db=new Metadata(path);
        var rows=db.Read("SELECT substr(t.title,1,140),substr(t.artist,1,140),CAST(t.duration_seconds AS INTEGER) FROM playlist_tracks pt JOIN tracks t ON t.id=pt.track_id WHERE pt.playlist_id="+
            key.ToString(CultureInfo.InvariantCulture)+" ORDER BY pt.position,pt.track_id LIMIT 3001",
            (name,artist,seconds)=>new Song(name,artist,int.TryParse(seconds,out int n)?n:0));
        return Prepare(rows,rows.Count>3000);
    }
    // Windows system SQLite, no provider deploy, no account, path, history, queue or audio columns queried.
    sealed class Metadata:IDisposable {
        const string Lib="winsqlite3.dll";
        [DllImport(Lib)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)]string path,out nint db,int flags,nint vfs);
        [DllImport(Lib)] static extern int sqlite3_busy_timeout(nint db,int ms);
        [DllImport(Lib)] static extern int sqlite3_close(nint db);
        [DllImport(Lib)] static extern int sqlite3_exec(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)]string query,nint cb,nint data,nint error);
        [DllImport(Lib)] static extern int sqlite3_prepare_v2(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,int bytes,out nint stmt,nint tail);
        [DllImport(Lib)] static extern int sqlite3_step(nint stmt);
        [DllImport(Lib)] static extern nint sqlite3_column_text(nint stmt,int column);
        [DllImport(Lib)] static extern int sqlite3_finalize(nint stmt);
        nint db;
        public Metadata(string file){
            if(!Path.IsPathFullyQualified(file)||file.StartsWith(@"\\")||!File.Exists(file))
                throw new InvalidDataException("找不到歌单。请选择 kugou-player.db 或读取 KA 当前歌单页");
            if(sqlite3_open_v2(file,out db,1,0)!=0){Dispose();throw new IOException("打不开 KA 歌单库");}
            sqlite3_busy_timeout(db,1500);
            if(sqlite3_exec(db,"PRAGMA trusted_schema=OFF; PRAGMA query_only=ON; PRAGMA temp_store=MEMORY;",0,0,0)!=0){
                Dispose();throw new IOException("无法读取歌单，请稍后再试");
            }
        }
        public List<T> Read<T>(string sql,Func<string,string,string,T> map){
            if(sqlite3_prepare_v2(db,sql,-1,out var stmt,0)!=0)
                throw new InvalidDataException("读不了本地歌单，请在 KA 打开歌单后点「读取当前歌单页」");
            try{
                var result=new List<T>();int code;
                string Get(int i)=>Marshal.PtrToStringUTF8(sqlite3_column_text(stmt,i))??"";
                while((code=sqlite3_step(stmt))==100)result.Add(map(Get(0),Get(1),Get(2)));
                if(code!=101)throw new IOException("歌单暂不可读，请稍后重试");
                return result;
            }finally{sqlite3_finalize(stmt);}
        }
        public void Dispose(){if(db!=0){sqlite3_close(db);db=0;}}
    }
}
internal static partial class KaPlayer {
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    static bool Own(nint h,int pid)=>h!=0 && GetWindowThreadProcessId(h,out var p)!=0&&p==pid;
    static A? By(A root,AutomationProperty key,string name)=>
        root.FindFirst(TreeScope.Descendants,new PropertyCondition(key,name));
    static A? Id(A root,string id)=> By(root,A.AutomationIdProperty,id);
    static A? Named(A root,string name)=>By(root,A.NameProperty,name);
    static A[] All(A root)=>root.FindAll(TreeScope.Descendants,Condition.TrueCondition).Cast<A>().ToArray();
    static int Duration(string text)=>TimeSpan.TryParseExact(text,new[]{@"mm\:ss",@"hh\:mm\:ss",@"m\:ss",@"h\:mm\:ss"},CultureInfo.InvariantCulture,out var t)?(int)t.TotalSeconds:0;
    static (A row,ResultRow item)[] Rows(A panel,int max){
        List<(A,ResultRow)> res=new();
        foreach(A row in panel.FindAll(TreeScope.Descendants,new PropertyCondition(A.ClassNameProperty,"ListBoxItem"))){
            var more=Id(row,"MoreButton");var play=Named(row,"播放歌曲");
            if(more==null||play==null)continue;
            var words=All(row).Where(x=>x.Current.ControlType==ControlType.Text).Select(x=>x.Current.Name).ToArray();
            if(words.Length<2)continue;
            var song=Song.Parse(words[0],words[1],Duration(words[^1]));
            var hint=string.Join(" ",row.Current.HelpText,play.Current.HelpText,more.Current.HelpText,
                words.Length>4?string.Join(" ",words.Skip(3).SkipLast(1)):"");
            res.Add((row,new(song,words.Length>3?words[2]:"",row.Current.IsEnabled&&play.Current.IsEnabled&&more.Current.IsEnabled,hint)));
            if(res.Count>=max)break;
        }
        return res.ToArray();
    }
    // Only examine the SongList of a detail page. Never scroll/click KA, and never read the playback queue.
    public static ImportPreview VisiblePlaylist(){
        if(Program.IsCheck)throw new InvalidOperationException("自检不接触播放器");
        var apps=Process.GetProcessesByName(Name);
        try{
            if(apps.Length!=1)throw new InvalidOperationException("请只打开一个 KA Music");
            var h=apps[0].MainWindowHandle;
            if(!Own(h,apps[0].Id))throw new InvalidOperationException("请在 KA 里打开要导入的歌单");
            var window=AutomationElement.FromHandle(h);
            if(Id(window,"SearchOverlayRoot")!=null)throw new InvalidOperationException("请先关闭 KA 搜索，并打开歌单详情");
            var lists=window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"SongList"))
                .Cast<AutomationElement>().Where(e=>!e.Current.IsOffscreen).Take(2).ToArray();
            if(lists.Length!=1||Named(window,"批量操作")==null)throw new InvalidOperationException("请在 KA 里只打开要导入的歌单");
            var rows=Rows(lists[0],301);
            if(rows.Length==0)throw new InvalidOperationException("还没读到歌，请等歌单加载完再试");
            return PlaylistReader.Prepare(rows.Select(x=>x.item.Song),true);
        }finally{foreach(var app in apps)app.Dispose();}
    }
}

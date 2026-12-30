using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace KADesk;

internal sealed record Cue(int Time,string Text);
internal sealed record Caption(string Previous,string Current,string Next,int Index);
internal sealed class LrcBank(string home) {
    static readonly Regex stamps=new(@"\[(\d{1,3}):([0-5]\d)(?:[.:](\d{1,3}))?\]",RegexOptions.CultureInvariant);
    readonly string folder=Path.Combine(home,"LyricSheets");
    string loaded="";
    Cue[] cues=[];
    static string Key(Song s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.Key)));
    string FileOf(string id)=>Path.Combine(folder,id+".json");
    public (string Title,string Artist,int Count) Import(string data,string title,string artist){
        if(data.Contains('\uFFFD')||Encoding.UTF8.GetByteCount(data)>262144)
            throw new InvalidDataException("请使用不超过 256 KiB 的 UTF-8 LRC");
        string Tag(string k)=>Regex.Match(data,@"\["+k+@":([^\]\r\n]{1,200})\]",RegexOptions.IgnoreCase).Groups[1].Value;
        title=Line.Clean(string.IsNullOrWhiteSpace(title)?Tag("ti"):title,120);
        artist=Line.Clean(string.IsNullOrWhiteSpace(artist)?Tag("ar"):artist,120);
        if(Line.Norm(title)==""||Line.Norm(artist)=="")throw new InvalidDataException("请填好歌名和歌手，或点「填入正在播放的歌」");
        int.TryParse(Tag("offset"),out int offset);offset=Math.Clamp(offset,-120000,120000);
        var entries=new SortedDictionary<int,string>();
        foreach(var row in data.Split('\n')){
            if(row.Length>4096)throw new InvalidDataException("有一行歌词太长，请缩短后再导入");
            var matches=stamps.Matches(row);if(matches.Count==0)continue;
            string text=Line.Clean(stamps.Replace(row,""),160);
            foreach(Match m in matches){
                int ms=(int.Parse(m.Groups[1].Value)*60+int.Parse(m.Groups[2].Value))*1000+int.Parse(m.Groups[3].Value.PadRight(3,'0'))-offset;
                if(entries.TryGetValue(ms,out var prior)&&prior!=""){
                    if(text!=""&&!prior.Split(" ／ ").Contains(text))entries[ms]=Line.Clean(prior+" ／ "+text,340);
                }else entries[ms]=text;
                if(entries.Count>5000)throw new InvalidDataException("最多 5000 个时间点");
            }
        }
        if(!entries.Values.Any(x=>x!=""))throw new InvalidDataException("没找到带时间的歌词，请检查每行开头是否有 [分:秒.毫秒]");
        var lines=entries.Select(x=>new Cue(x.Key,x.Value)).ToArray();
        Directory.CreateDirectory(folder);
        var path=FileOf(Key(new Song(title,artist)));
        File.WriteAllText(path+".new",JsonSerializer.Serialize(lines,Program.Json));
        if(File.Exists(path))File.Replace(path+".new",path,path+".bak",true);
        else File.Move(path+".new",path);
        loaded="";
        return (title,artist,lines.Length);
    }
    // Only these three lines go to the overlay. Positive shift advances the subtitles.
    public Caption? Frame(Media media,Extras settings){
        if(!settings.Lyrics||!media.Online||media.Song==null||media.Total<=0||!double.IsFinite(media.Position))return null;
        var id=Key(media.Song);
        if(loaded!=id){
            loaded=id;cues=[];
            try{
                var file=new FileInfo(FileOf(id));
                if(file.Exists&&file.Length<12000000)cues=JsonSerializer.Deserialize<Cue[]>(File.ReadAllText(file.FullName),Program.Json)??[];
            }catch{cues=[];}
        }
        if(cues.Length==0)return null;
        int ms=(int)Math.Round(media.Position*1000)+settings.Shift;
        int lo=0,hi=cues.Length;
        while(lo<hi){int mid=lo+(hi-lo)/2;if(cues[mid].Time<=ms)lo=mid+1;else hi=mid;}
        string At(int index){
            if(index<0||index>=cues.Length)return "";
            var line=cues[index].Text;
            int divider=settings.FirstLineOnly?line.IndexOf(" ／ ",StringComparison.Ordinal):-1;
            return divider<0?line:line[..divider];
        }
        return new(At(lo-2),At(lo-1),At(lo),lo-1);
    }
}

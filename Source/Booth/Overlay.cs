using System.Text.Json;
using System.Text.RegularExpressions;
namespace KADesk;

// Settings belong to this room, not to the OBS URL. The OBS listener accepts GETs only.
internal sealed record WidgetRow(int Id,string Text,string From);
internal sealed record WidgetStyle(
    int Width=960,int Scale=200,int Opacity=94,int Corner=38,int Rows=3,
    string Background="#132a3b",string Ink="#ffffff",string Accent="#9ef3d7",string Highlight="#ffcc91",
    string Font="system",bool Status=true,bool Hint=true,string HintText="",string EmptyText="",
    bool Artist=true,bool Names=true,bool Progress=true,bool Numbers=true,bool Shadow=false,bool HideIdle=false,
    int Height=0,bool Scroll=true,bool Next=false){
    public WidgetStyle Valid(){
        static string Color(string? input,string fallback)=>input!=null&&Regex.IsMatch(input,@"\A#[0-9a-fA-F]{6}\z")
            ?input.ToLowerInvariant():fallback;
        // Keep punctuation and emoji in the host's text. It is never interpreted as markup.
        static string Label(string? raw,int limit){
            var value=Regex.Replace(raw??"",@"[\p{Cc}\s\u202a-\u202e\u2066-\u2069]+"," ").Trim();
            if(value.Length<=limit)return value;
            return value[..(char.IsHighSurrogate(value[limit-1])?limit-1:limit)];
        }
        // The editor allows up to three authored lines. Further breaks become spaces.
        var lines=(HintText??"").ReplaceLineEndings("\n").Split('\n')
            .Select(line=>Label(line,96)).Where(line=>line.Length!=0).ToArray();
        var notice=string.Join('\n',lines.Take(2).Append(string.Join(' ',lines.Skip(2)))).TrimEnd();
        if(notice.Length>96)notice=notice[..(char.IsHighSurrogate(notice[95])?95:96)].TrimEnd();
        var standard=new WidgetStyle();
        return this with {
            Width=Math.Clamp(Width,260,1920),Height=Height<=0?0:Math.Clamp(Height,140,2160),Scale=Math.Clamp(Scale,75,250),
            Opacity=Math.Clamp(Opacity,0,100),Corner=Math.Clamp(Corner,0,80),Rows=Math.Clamp(Rows,0,8),
            Background=Color(Background,standard.Background),Ink=Color(Ink,standard.Ink),
            Accent=Color(Accent,standard.Accent),Highlight=Color(Highlight,standard.Highlight),
            Font=Font is "serif" or "round" or "system"?Font:standard.Font,
            HintText=notice,EmptyText=Label(EmptyText,32)
        };
    }
    public string PublicState(Options rules,Media media,string from,string feedback,Caption? lyric,int count,IEnumerable<WidgetRow> items,bool receiving=true,string resultFeedback=""){
        // Redact before serializing: hiding a name only in CSS would still expose it via /state.
        var song=media.Song;
        return JsonSerializer.Serialize(new{
            widget=Hint?this:this with{HintText=""},feedbackEnabled=rules.Feedback,
            accepting=Hint&&HintText.Contains("{收歌状态}")?(bool?)receiving:null,
            lyric,alias=Hint?rules.Alias:"",title=song?.Title??"",media.Playing,
            current=song==null?null:new{song.Title,artist=Artist?song.Artist:""},
            from=Names?from:"",feedback=rules.Feedback?(Names?feedback:resultFeedback):"",
            media.Position,media.Total,count,
            items=items.Take(Rows).Select(x=>new{id=Numbers?x.Id:0,x.Text,from=Names?x.From:""})
        },Program.Json);
    }
}
internal sealed partial class Edition {
    public WidgetStyle Widget {get;set;}=new();
}
internal sealed partial class Desk {
    void SaveWidget(JsonElement message){
        if(!message.TryGetProperty("scope",out var scope)||scope.ToString()!=q.Scope){
            Notice("房间已切换，请重新编辑挂件");return;
        }
        var next=message.GetProperty("widget").Deserialize<WidgetStyle>(Program.Json)?.Valid()
            ??throw new JsonException("挂件设置为空");
        var feedback=message.GetProperty("feedback").GetBoolean();
        var prior=q.Plus.Widget;var rules=q.Rules;
        q.Plus.Widget=next;
        // Share the existing feedback switch with the Rules dialog; do not replace other settings.
        q.Rules=rules with{Feedback=feedback};q.Touch();
        bool ok=Persist(true);
        if(!ok){
            q.Plus.Widget=prior;q.Rules=rules;q.Touch();
        }else if(q.Scope=="local"){
            defaults=defaults with{Feedback=feedback};
        }
        Push();
        SendToPanel(new{kind="widgetSaved",scope=q.Scope,ok});
    }
}

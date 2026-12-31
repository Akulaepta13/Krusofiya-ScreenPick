using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
#if BROWSER_TEST || SCREEN_TEXT_TEST || UPDATE_WINDOW_TEST
    bool directGoogle;
#else
    bool directGoogle=true;
#endif
    sealed class SavedTranslation {
        internal string Text;
        internal List<Tuple<int,int,Color>> Source,Target;
    }
    [DataContract] sealed class GoogleReply {
        [DataMember] internal Sentence[] sentences {get;set;}
        [DataContract] internal sealed class Sentence {
            [DataMember] internal string orig {get;set;}
            [DataMember] internal string trans {get;set;}
        }
    }
    // Do not send a second request through the browser after a refusal or a rate limit.
    sealed class GoogleUnavailable:Exception {}

    static GoogleReply PostTranslation(string phrase,string language,CancellationToken token,string source){
        token.ThrowIfCancellationRequested();
        if(!FitsTranslation(phrase))return null;
        var uri="https://translate.googleapis.com/translate_a/single?client=gtx&sl="+
            (source=="ru" || source=="de"?source:"auto")+"&dt=t&dj=1&tl="+(language=="ru"?"ru":"en");
        var request=(HttpWebRequest)WebRequest.Create(uri);
        request.Method="POST";
        request.UserAgent="Krusofiya-ScreenPick/"+Updates.Current;
        request.ContentType="application/x-www-form-urlencoded; charset=UTF-8";
        request.AllowAutoRedirect=false;
        request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        request.Timeout=request.ReadWriteTimeout=3900;
        // Send this small, bounded POST without waiting for an interim HTTP 100 response.
        request.ContinueTimeout=0;
        var body=Encoding.UTF8.GetBytes("q="+TranslationQuery(phrase));
        request.ContentLength=body.Length;
        using(token.Register(request.Abort)){
            try{
                using(var input=request.GetRequestStream()){
                    token.ThrowIfCancellationRequested();
                    input.Write(body,0,body.Length);
                }
                using(var response=(HttpWebResponse)request.GetResponse()){
                    const int limit=512*1024;
                    if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>limit)return null;
                    using(var stream=response.GetResponseStream())
                    using(var json=new MemoryStream()){
                        byte[] buffer=new byte[8192];
                        int n;
                        while((n=stream.Read(buffer,0,buffer.Length))>0){
                            token.ThrowIfCancellationRequested();
                            if(json.Length+n>limit)return null;
                            json.Write(buffer,0,n);
                        }
                        json.Position=0;
                        return (GoogleReply)new DataContractJsonSerializer(typeof(GoogleReply)).ReadObject(json);
                    }
                }
            }catch(WebException e){
                token.ThrowIfCancellationRequested();
                using(var response=e.Response as HttpWebResponse){
                    if(response!=null && ((int)response.StatusCode==429 || (int)response.StatusCode==403 ||
                        (int)response.StatusCode==401))throw new GoogleUnavailable();
                }
                return null;
            }catch(SerializationException){return null;}
            catch(IOException){token.ThrowIfCancellationRequested();return null;}
        }
    }

    // Each source line may be split across several sentences. Refuse a shifted or merged response.
    static string[] GoogleLines(GoogleReply reply,string[] sent){
        if(reply==null || reply.sentences==null)return null;
        var result=new string[sent.Length];
        var original=new StringBuilder();
        var translated=new StringBuilder();
        int index=0;
        foreach(var pair in reply.sentences){
            if(index==sent.Length)return null;
            if(pair==null || string.IsNullOrEmpty(pair.orig) || pair.trans==null)return index==0?null:result;
            // A response may group several complete lines into a single sentence pair.
            // Never assign a suffix after a lost, shifted or empty line.
            int newline=pair.orig.IndexOf('\n');
            if(newline>=0 && newline<pair.orig.Length-1){
                var input=original.Append(pair.orig).ToString().Replace("\r\n","\n").Split('\n');
                var output=translated.Append(pair.trans).ToString().Replace("\r\n","\n").Split('\n');
                bool terminated=input.Last()=="";
                int count=input.Length-(terminated?1:0);
                if(index+count>sent.Length || !terminated && index+count!=sent.Length ||
                    output.Length!=count && !(terminated && output.Length==count+1 && output.Last()=="") ||
                    !sent.Skip(index).Take(count).SequenceEqual(input.Take(count)) ||
                    output.Take(count).Any(s=>string.IsNullOrWhiteSpace(s) || s.Contains('\r')))return index==0?null:result;
                foreach(string line in output.Take(count))result[index++]=line.Trim();
                original.Clear();translated.Clear();
                continue;
            }
            original.Append(pair.orig);
            translated.Append(pair.trans);
            if(!pair.orig.EndsWith("\n",StringComparison.Ordinal))continue;
            if(original.ToString().TrimEnd('\r','\n')!=sent[index])return index==0?null:result;
            result[index++]=translated.ToString().Trim();
            original.Clear();translated.Clear();
        }
        if(index==sent.Length-1 && original.ToString()==sent[index])result[index++]=translated.ToString().Trim();
        return index>0?result:null;
    }

    // Separate tag range between the protected literals and WebView2 envelopes.
    static string AccentTag(int n){return "[["+(78000000+n)+"]]";}
    static int MaskedOffset(TranslationPart part,int offset){
        foreach(Match tag in translationTag.Matches(part.Text)){
            if(offset<=tag.Index)break;
            int original=part.Literals[tag.Value].Length;
            if(offset<tag.Index+original)return -1;
            offset+=tag.Length-original;
        }
        return offset;
    }
    static string MarkAccents(TranslationPart part,List<Tuple<int,int,Color>> spans){
        string text=part.Text;
        if(spans==null || spans.Count==0 || spans.Count>6)return text;
        var marked=new List<Tuple<int,int,Color>>();
        for(int i=spans.Count-1;i>=0;i--){
            var span=spans[i];
            int start=MaskedOffset(part,span.Item1),end=MaskedOffset(part,span.Item1+span.Item2);
            if(start<0 || end-start<3 || !text.Substring(start,end-start).Any(char.IsLetter))continue;
            int id=2*marked.Count;
            text=text.Insert(end,AccentTag(id+1)).Insert(start,AccentTag(id));
            marked.Add(span);
        }
        if(marked.Count>0)part.SourceColors=marked;
        return text;
    }
    static string RestoreColors(TranslationPart part,string output){
        part.TargetColors=null;
        if(output==null)return null;
        string raw=NormalizeTags(output);
        if(part.SourceColors==null)return part.Restore(raw);
        var spans=new List<Tuple<int,int,Color>>();
        var plain=new StringBuilder();
        int last=0,active=-1,start=0;
        var used=new HashSet<int>();
        foreach(Match match in translationTag.Matches(raw)){
            int tag=int.Parse(match.Value.Substring(2,8))-78000000;
            if(tag<0 || tag>=part.SourceColors.Count*2)continue;
            plain.Append(raw,last,match.Index-last);
            last=match.Index+match.Length;
            // Offset after protected literals are expanded to their local values.
            int pos=plain.Length;
            foreach(var literal in part.Literals)
                pos+=CountTag(plain.ToString(),literal.Key)*(literal.Value.Length-literal.Key.Length);
            if(tag%2==0){
                if(active>=0 || !used.Add(tag))return null;
                active=tag;start=pos;
            }else{
                if(active<0 || tag!=active+1 || pos<=start)return null;
                spans.Add(Tuple.Create(start,pos-start,part.SourceColors[active/2].Item3));
                active=-1;
            }
        }
        if(active>=0 || spans.Count!=part.SourceColors.Count)return null;
        plain.Append(raw,last,raw.Length-last);
        var value=part.Restore(plain.ToString());
        if(value!=null){
            int offset=0;
            while(offset<plain.Length && char.IsWhiteSpace(plain[offset]))offset++;
            for(int i=0;i<spans.Count;i++){
                var span=spans[i];
                int begin=Math.Max(0,span.Item1-offset),end=Math.Min(value.Length,span.Item1+span.Item2-offset);
                if(end<=begin)return null;
                spans[i]=Tuple.Create(begin,end-begin,span.Item3);
            }
            part.TargetColors=spans;
        }
        return value;
    }
    static string[] DirectTranslation(TranslationBatch batch,string language,BitmapSource frame,
        List<OcrSelection.Block> blocks,bool style,CancellationToken token,
        Func<string,string,CancellationToken,GoogleReply> reply=null){
        var send=batch.Parts.Select(p=>p.Text).ToArray();
        if(send.Length==0 || batch.Parts.Any(p=>!ValidProtectedTags(p.Text,p.Text,p.Literals)))return null;
        foreach(var part in batch.Parts)part.SourceColors=part.TargetColors=null;
        int available=4500-send.Sum(s=>s.Length)-send.Length+1;
        int encoded=12000-send.Sum(s=>TranslationQuery(s).Length)-(send.Length-1)*3;
        if(style)for(int i=0;i<send.Length && available>=24;i++){
            token.ThrowIfCancellationRequested();
            var part=batch.Parts[i];var block=blocks[part.Block];
            if(block.Words==null || block.Words.Count<3 || part.Restore(part.Text)!=block.Text)continue;
            string marked=MarkAccents(part,SourceAccents(frame,block));
            int added=TranslationQuery(marked).Length-TranslationQuery(send[i]).Length;
            if(marked.Length-send[i].Length>available || added>encoded){part.SourceColors=null;continue;}
            available-=marked.Length-send[i].Length;
            encoded-=added;
            send[i]=marked;
        }
        string phrase=string.Join("\n",send);
        if(!FitsTranslation(phrase))return null;
        token.ThrowIfCancellationRequested();
        var response=reply==null?PostTranslation(phrase,language,token,batch.Source):reply(phrase,language,token);
        if(response==null)return null;
        // Misaligned text needs a smaller retry, not a new browser session.
        var raw=GoogleLines(response,send);
        if(raw==null)return new string[send.Length];
        for(int i=0;i<raw.Length;i++)raw[i]=RestoreColors(batch.Parts[i],raw[i]);
        return raw;
    }
}

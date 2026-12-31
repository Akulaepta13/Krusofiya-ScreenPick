using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class OcrAgreement {
    const string LatinShapes="ABCEHKMOPTXYaceopxy";
    const string CyrillicShapes="АВСЕНКМОРТХУасеорху";
    const string OpenPunctuation="\"'«“‘([{";
    const string ClosePunctuation="\"'»”’)]},.!?:;…";

    static bool Latin(char c){return c>='a' && c<='z' || c>='A' && c<='Z';}
    static bool Cyrillic(char c){return c>='\u0400' && c<='\u052f' && char.IsLetter(c);}

    internal static bool SameLatinShapes(string original,string latin){
        if(original.Length!=latin.Length || original==latin)return false;
        for(int i=0;i<original.Length;i++){
            if(original[i]==latin[i])continue;
            int shape=CyrillicShapes.IndexOf(original[i]);
            if(shape<0 || LatinShapes[shape]!=latin[i])return false;
        }
        return true;
    }

    static readonly Regex NumberedId=new Regex(@"^[A-ZА-ЯЁ]{2,6}-[0-9]{3,}[.,;:!?]?$");

    // Both readings must agree on the prefix shapes and at least two digits.
    // Repair the numeric tail separately from the choice of alphabet for the label.
    internal static string IdDigits(OcrWord word,string peer,bool restoreCase=false){
        string original=word.Text;
        int dash=original.IndexOf('-');
        if(dash<2 || original.Length!=peer.Length || peer[dash]!='-' || !NumberedId.IsMatch(peer))return original;
        string prefix=original.Substring(0,dash),other=peer.Substring(0,dash);
        if(restoreCase && prefix.Equals(other,StringComparison.OrdinalIgnoreCase))prefix=other;
        if(prefix!=other && !SameLatinShapes(prefix,other))return original;
        int digits=0,changes=0;
        for(int i=dash+1;i<original.Length;i++){
            if(original[i]==peer[i]){
                if(char.IsDigit(original[i]))digits++;
                continue;
            }
            if(!(original[i]=='З' && peer[i]=='3' || original[i]=='О' && peer[i]=='0' ||
                original[i]=='б' && peer[i]=='6'))return original;
            changes++;
        }
        if(digits<2 || changes==0 || changes>2)return original;
        // A confirmed letter invalidates the numeric suffix, but not independent
        // evidence for the prefix's case in the same alphabet.
        return prefix+(word.RoundLetter?original:peer).Substring(dash);
    }

    internal static bool TranslationLatin(char c){
        return Latin(c) || c>='\u00c0' && c<='\u024f' && char.IsLetter(c) || c=='ẞ';
    }

    internal static bool TranslationStemPeer(OcrWord word){
        string text=word.Text,peer=word.PeerText;
        if(peer==null || text.Length!=peer.Length)return false;
        int start,end;
        Core(text,out start,out end);
        if(end-start<5 || !Latin(text[start]) || !char.IsUpper(text[start]))return false;
        int stem=text.IndexOf('I',start+1,end-start-2);
        return stem>=0 && peer[stem]=='l' && text.Remove(stem,1)==peer.Remove(stem,1) &&
            peer.Skip(start+1).Take(end-start-1).All(c=>Latin(c) && char.IsLower(c));
    }

    internal static bool TranslationZeroPeer(OcrWord word){
        string text=word.Text,peer=word.PeerText;
        if(peer==null || text.Length<2 || text[0]!='0' || text.Length!=peer.Length)return false;
        if(text.Length==2)return text[1]>='a' && text[1]<='z' && peer=="o"+text[1];
        // Only the leading glyph may disagree. Exclude codes, hex values and all-caps identifiers.
        return (peer[0]=='O' || peer[0]=='o') && string.CompareOrdinal(text,1,peer,1,text.Length-1)==0 &&
            Regex.IsMatch(text,@"\A0(?![xX][0-9A-Fa-f]+\b)[a-z]{3,}(?:[A-Z][a-z]+)*[.,;:!?]?\z");
    }

    internal static bool TranslationPeer(OcrWord word,int proseWords){
        string before=word.Text,after=word.PeerText;
        if(before==after || word.Rotated || after==null || word.Bounds.Height<7 || Math.Abs(before.Length-after.Length)>2)return false;
        // A large heading can exceed the ordinary word crop. Only recheck a disputed
        // initial I/l in otherwise lowercase prose, within the existing OCR budget.
        if(LargeTranslationWord(word)){
            return proseWords>=2 && word.Bounds.Height<=192 && word.Bounds.Width<=1024 &&
                before.Length>=4 && before.Length==after.Length && before[0]=='I' && after[0]=='l' &&
                "aeiouy".IndexOf(after[1])>=0 && // avoid turning Input or Install into lnput or lnstall
                string.CompareOrdinal(before,1,after,1,before.Length-1)==0 && after.All(c=>c>='a' && c<='z');
        }
        if(TranslationZeroPeer(word))return proseWords>=(before.Length==2?3:2);
        int start,end,peerStart,peerEnd;
        Core(before,out start,out end);
        Core(after,out peerStart,out peerEnd);
        if(end-start<3 || peerEnd-peerStart<3 || start!=peerStart || before.Length-end!=after.Length-peerEnd ||
            string.CompareOrdinal(before,0,after,0,start)!=0 ||
            string.CompareOrdinal(before,end,after,peerEnd,before.Length-end)!=0)return false;
        var original=before.Substring(start,end-start);
        var peer=after.Substring(peerStart,peerEnd-peerStart);
        if(!Regex.IsMatch(peer,@"^\p{L}+(?:-\p{L}+)?$") || !peer.Where(char.IsLetter).All(TranslationLatin) ||
            !original.All(c=>char.IsLetter(c) || c=='-' || c=='[' || c=='|' || char.IsDigit(c)) ||
            original.Count(c=>c=='-')!=peer.Count(c=>c=='-'))return false;
        var digits=original.Select((c,i)=>new{c,i}).Where(item=>char.IsDigit(item.c)).ToArray();
        if(digits.Length==0)return true;
        if(digits.Length!=1 || proseWords<2 || original.Length!=peer.Length || original.Contains("-"))return false;
        int at=digits[0].i;
        return at>0 && at+1<original.Length && "015".Contains(original[at]) && TranslationLatin(peer[at]) &&
            original.Remove(at,1).Equals(peer.Remove(at,1),StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TinyLabelPeer(OcrWord word){
        string text=word.Text,peer=word.PeerText;
        if(peer==null || word.Rotated || word.Bounds.Height<8 || word.Bounds.Height>18 ||
            word.Bounds.Width>200 || text.Length<4 || peer.Length<4 || Math.Abs(text.Length-peer.Length)>3 ||
            !text.Any(char.IsLower) || !peer.All(TranslationLatin) || !peer.Skip(1).All(char.IsLower))return false;
        // A stem in a tiny label can also be read as an apostrophe. Reject identifiers and numbers.
        return text.All(Cyrillic) || text.Length==peer.Length && Cyrillic(text[0]) && Cyrillic(text.Last()) &&
            text.Count(c=>c=='\'')==1 && text.All(c=>Cyrillic(c) || c=='\'');
    }

    internal static bool LargeTranslationWord(OcrWord word){return word.Bounds.Height>42 || word.Bounds.Width>260;}

    internal static bool ConfirmedTranslationPeer(OcrWord word,PaddleLine read){
        if(read==null || read.Glyphs.Length!=read.Text.Length || read.Confidence<.91f)return false;
        if(LargeTranslationWord(word))return read.Text==word.PeerText && read.Confidence>=.975f &&
            read.Glyphs.Length>0 && read.Glyphs[0].Confidence>=.985f;
        if(TranslationZeroPeer(word) && word.Text.Length>2){
            // Two recognizers must agree on every letter. A fused run may need spaces restored.
            return read.Confidence>=.975f && read.Glyphs[0].Confidence>=.985f &&
                read.Text.Replace(" ","")==word.PeerText && read.Text.Split(' ').All(part=>part.Length>=2);
        }
        if(read.Text!=word.PeerText)return false;
        if(TranslationZeroPeer(word) && read.Glyphs[0].Confidence<.985f)return false;
        bool stem=TranslationStemPeer(word);
        for(int i=0;i<word.Text.Length;i++){
            if(stem && word.Text[i]=='I' && read.Text[i]=='l' && read.Glyphs[i].Confidence<.97f)return false;
            if(char.IsDigit(word.Text[i]) && (i>=read.Glyphs.Length || read.Glyphs[i].Confidence<.96f))return false;
        }
        return true;
    }

    static readonly Regex signedNumber=new Regex(@"^[-−][0-9]+(?:[.,][0-9]+)*[%‰]?$",RegexOptions.CultureInvariant);

    internal static string EdgeCandidate(OcrWord word){
        string original=word.Text,peer=word.PeerText;
        if(word.Rotated || string.IsNullOrEmpty(original) || original.Length<2 || word.Bounds.Height<8 || word.Bounds.Height>48 ||
            word.Bounds.Width>190)return null;
        if((original[0]=='-' || original[0]=='−') && signedNumber.IsMatch(original))return "~"+original.Substring(1);
        if(original.Length>=4 && original.EndsWith("L",StringComparison.Ordinal) &&
            peer==original.Substring(0,original.Length-1)+"l." &&
            original.Take(original.Length-1).All(Latin))return peer;
        return null;
    }

    internal static string ConfirmEdge(BitmapSource frame,OcrWord word,string candidate,CancellationToken token,ref int attempts){
        if(frame==null || !frame.IsFrozen)return null;
        bool wave=candidate[0]=='~';
        if(!EdgeInk(frame,word.Bounds,wave))return null;
        var bounds=word.Bounds;bounds.Inflate(0,2);
        attempts++;
        var read=PaddleOcr.ReadLine(frame,bounds,token);
        if(read==null || read.Text!=candidate || read.Glyphs.Length!=candidate.Length || read.Confidence<.93f)return null;
        int edge=wave?0:candidate.Length-1;
        return read.Glyphs[edge].Confidence>=(wave?.85f:.92f)?candidate:null;
    }

    // A flat sign or a connected capital foot must survive even when the recognizer predicts punctuation.
    static bool EdgeInk(BitmapSource frame,Rect bounds,bool leading){
        int left=Math.Max(0,(int)Math.Floor(bounds.Left)),right=Math.Min(frame.PixelWidth,(int)Math.Ceiling(bounds.Right));
        int top=(int)Math.Floor(bounds.Top)-2,bottom=(int)Math.Ceiling(bounds.Bottom)+2;
        int width=right-left,height=bottom-top;
        if(width<5 || top<0 || bottom>frame.PixelHeight)return false;
        var crop=new CroppedBitmap(frame,new Int32Rect(left,top,width,height));
        var gray=new FormatConvertedBitmap(crop,PixelFormats.Gray8,null,0);
        var pixels=new byte[width*height];gray.CopyPixels(pixels,width,0);
        int start=0,stop=0,minY=height,maxY=-1;
        var centers=new double[width];
        for(int i=0;i<width;i++){
            int x=leading?i:width-1-i;
            int background=(pixels[x]+pixels[(height-1)*width+x])/2;
            int total=0,weighted=0,first=height,last=-1;
            for(int y=1;y<height-1;y++){
                int ink=Math.Abs(pixels[y*width+x]-background);
                if(ink<55)continue;
                total+=ink;weighted+=y*ink;first=Math.Min(first,y);last=y;
            }
            if(total==0){if(stop!=0)break;continue;}
            if(stop==0)start=i;
            stop=i+1;centers[i]=(double)weighted/total;
            minY=Math.Min(minY,first);maxY=Math.Max(maxY,last);
        }
        int span=stop-start,inkHeight=maxY-minY+1;
        if(stop>=width-1 || start>2 || span<2)return false;
        if(!leading)return span<=(height-4)*.28 && inkHeight<=(height-4)*.28 && minY>=height*.59 && maxY>=height*.69;
        if(span<6 || span>(height-4)*.76 || inkHeight>(height-4)*.34)return false;
        double low=centers[start],high=low;
        for(int i=start+1;i<stop-1;i++){
            double y=centers[i];
            if(y-low>=.55 && y-centers[stop-1]>=.55 || high-y>=.55 && centers[stop-1]-y>=.55)return true;
            low=Math.Min(low,y);high=Math.Max(high,y);
        }
        return false;
    }

    static void Core(string text,out int first,out int last){
        first=0;last=text.Length;
        while(first<last && OpenPunctuation.IndexOf(text[first])>=0)first++;
        while(last>first && ClosePunctuation.IndexOf(text[last-1])>=0)last--;
    }

    internal static bool IsAmbiguous(OcrWord original,OcrWord alternative){
        if(alternative==null || original.Text==null || alternative.Text==null)return false;
        string before=original.Text,after=alternative.Text;
        if(before.Length!=after.Length || before==after)return false;
        int first,last;
        Core(before,out first,out last);
        if(last-first<4 || string.CompareOrdinal(before,0,after,0,first)!=0 ||
            string.CompareOrdinal(before,last,after,last,before.Length-last)!=0)return false;
        bool tiny=TinyDigitPeer(original,alternative);
        int symbols=0,script=0,digits=0,casing=0;
        bool latin=Latin(after[first]);
        string foreign=latin?CyrillicShapes:LatinShapes;
        string native=latin?LatinShapes:CyrillicShapes;
        for(int i=first;i<last;i++){
            if(before[i]==after[i]){
                if(latin?!Latin(before[i]):!Cyrillic(before[i]))return false;
                continue;
            }
            if((latin?Latin(before[i]) && Latin(after[i]):Cyrillic(before[i]) && Cyrillic(after[i])) &&
                char.ToUpperInvariant(before[i])==char.ToUpperInvariant(after[i])){
                casing++;
                continue;
            }
            int shape=foreign.IndexOf(before[i]);
            if(shape>=0 && native[shape]==after[i])script++;
            else if((tiny && before[i]=='9' && after[i]=='g') || Confusable(before[i],after[i],latin,i>first && i+1<last)){
                symbols++;
                if(char.IsDigit(before[i]) || char.IsDigit(after[i]))digits++;
            }
            else return false;
        }
        bool caseOnly=casing>0 && symbols==0 && script==0;
        bool scriptOnly=casing==0 && symbols==0 && script>=1 && script<=2 && last-first-script>=3;
        bool letterShape=casing==0 && script==0 && (tiny || symbols==1 || symbols==2 && digits==0 && last-first>=5);
        if(!caseOnly && !scriptOnly && !letterShape)return false;
        Rect area=original.Bounds,other=alternative.Bounds;
        area.Intersect(other);
        return !area.IsEmpty && area.Width>=.85*Math.Max(original.Bounds.Width,other.Width) &&
            area.Height>=.72*Math.Max(original.Bounds.Height,other.Height);
    }

    static bool Confusable(char before,char after,bool latin,bool inside){
        if(latin && "1lI".IndexOf(before)>=0 && "1lI".IndexOf(after)>=0)
            return inside || before!='1' && after!='1';
        string rounded=latin?"0Oo":"0Оо";
        return inside && (before=='0' || after=='0') && rounded.IndexOf(before)>=0 && rounded.IndexOf(after)>=0;
    }

    static bool Alphabets(string text,int first,int last,out int latin,out int cyrillic){
        latin=cyrillic=0;
        for(int i=first;i<last;i++){
            if(Latin(text[i]))latin++;
            else if(Cyrillic(text[i]))cyrillic++;
            else return false;
        }
        return true;
    }

    internal static bool LineCandidate(OcrWord word){
        string before=word.Text,after=word.PeerText;
        if(string.IsNullOrEmpty(before) || string.IsNullOrEmpty(after) || before==after)return false;
        int first,last,peerFirst,peerLast;
        Core(before,out first,out last);
        Core(after,out peerFirst,out peerLast);
        int suffix=before.Length-last;
        if(first!=peerFirst || suffix!=after.Length-peerLast || last-first<3 || peerLast-peerFirst<3 ||
            string.CompareOrdinal(before,0,after,0,first)!=0 || string.CompareOrdinal(before,last,after,peerLast,suffix)!=0)return false;
        int latin,cyrillic,peerLatin,peerCyrillic;
        if(!Alphabets(before,first,last,out latin,out cyrillic) ||
            !Alphabets(after,peerFirst,peerLast,out peerLatin,out peerCyrillic) || peerLatin>0 && peerCyrillic>0)return false;
        if(latin>0 && cyrillic>0)return peerLatin>0?latin>cyrillic && latin>=3:cyrillic>latin && cyrillic>=3;
        if((latin>0)==(peerLatin>0))return true;
        string shapes=peerLatin>0?LatinShapes:CyrillicShapes;
        for(int i=peerFirst;i<peerLast;i++)if(shapes.IndexOf(after[i])<0)return true;
        return false;
    }

    // A peer is the other Windows language reading the same physical word.
    internal static string LineToken(BitmapSource frame,OcrWord word,string candidate,float confidence,bool technical,
        bool latinContext,Func<bool> checkedAlone){
        string original=word.Text;
        if(original==candidate || candidate.Length==0 || Math.Abs(candidate.Length-original.Length)>2)return original;
        // Changing an existing digit requires both a slashed glyph and a second reading.
        if(!technical && confidence>=.8f && word.ZeroCandidate!=null &&
            LocalOcr.HexPrefix(candidate)==LocalOcr.HexPrefix(word.ZeroCandidate))return LocalOcr.HexPrefix(candidate);
        int latin=0,cyrillic=0,digits=0;
        foreach(char c in candidate){
            if(Latin(c))latin++;
            if(Cyrillic(c))cyrillic++;
            if(char.IsDigit(c))digits++;
        }
        if(latin>0 && cyrillic>0 || confidence<.50f)return original;
        if(digits>=3 && NumericSuffix(original,candidate) && checkedAlone())return candidate;
        if(technical)return original;
        if(latin+cyrillic!=candidate.Length){
            if(confidence>=.95f && original.IndexOf('-')>=0){
                var repaired=IdDigits(word,candidate,confidence>=.97f);
                if(repaired!=original)return repaired;
            }
            if(confidence>=.90f && NumberedId.IsMatch(candidate) &&
                original.Equals(candidate,StringComparison.OrdinalIgnoreCase))return candidate;
            if(confidence>=.85f && latin>=3 && original.Length==candidate.Length && candidate.IndexOf('-')>0 &&
                original.Replace('—','-').Replace('–','-')==candidate && checkedAlone())return candidate;
            return original;
        }
        bool peer=candidate==word.PeerText;
        if(original.Equals(candidate,StringComparison.OrdinalIgnoreCase))return confidence>=.9f || peer || confidence>=.8f && checkedAlone()?candidate:original;
        bool foreign=false;
        int numbers=0;
        foreach(char c in original){
            if(char.IsDigit(c))numbers++;
            if(latin>0 && Cyrillic(c) || cyrillic>0 && Latin(c))foreign=true;
        }
        if(candidate.Length==1)return peer && latinContext && latin==1 && foreign && confidence>=.95f?candidate:original;
        if(numbers>0){
            if(!peer || candidate.Length<4 || numbers>2 || original.Length!=candidate.Length)return original;
            if(foreign && (confidence>=.90f && latinContext || checkedAlone()))return CheckStems(frame,word,candidate);
            if(confidence<.95f || !latinContext && numbers==1)return original;
            for(int i=0;i<original.Length;i++){
                if(original[i]==candidate[i])continue;
                if(!Confusable(original[i],candidate[i],true,i>0 && i<original.Length-1))return original;
                if(original[i]=='1' && Stem(frame,word,i)=='l')continue;
                if(numbers==1)return original;
            }
            return CheckStems(frame,word,candidate);
        }
        if(peer && (!foreign || latinContext || cyrillic>0) && (confidence>=.9f || checkedAlone()))return candidate;
        if(confidence>=.96f && original.Length>=3 && original.Length==candidate.Length){
            int changes=0;
            for(int i=0;i<original.Length;i++)
                if(char.ToUpperInvariant(original[i])!=char.ToUpperInvariant(candidate[i]))changes++;
            if(changes==1 && checkedAlone())return candidate;
        }
        return original;
    }

    internal static bool NumericSuffix(string original,string candidate){
        if(candidate.Length!=original.Length)return false;
        int suffix=candidate.Length;
        while(suffix>0 && char.IsDigit(candidate[suffix-1]))suffix--;
        if(suffix==candidate.Length || suffix==0)return false;
        bool version=candidate[suffix-1]=='.';
        if(!version && suffix>candidate.Length-3)return false;
        int changes=0,matchingDigits=0,added=0;
        for(int i=0;i<candidate.Length;i++){
            if(!Latin(candidate[i]) && !char.IsDigit(candidate[i]) && candidate[i]!='_' && candidate[i]!='.')return false;
            if(original[i]==candidate[i]){
                if(char.IsDigit(original[i]))matchingDigits++;
                continue;
            }
            if(char.IsDigit(original[i]))return false;
            if(i>=suffix){
                if(version && ("OoОо".IndexOf(original[i])<0 || candidate[i]!='0') ||
                    !version && !Latin(original[i]))return false;
                added++;
            }else if(version || !Latin(original[i]) || !Latin(candidate[i]))return false;
            changes++;
        }
        return changes<=2 && (matchingDigits>=2 && added==1 || !version && matchingDigits==1 && added==2);
    }

    internal static string JoinCandidate(OcrWord left,OcrWord right){
        string before=left.Text,tail=right.Text,peer=right.PeerText;
        if(left.Line!=right.Line || string.IsNullOrEmpty(before) || before.Length<4 ||
            before[before.Length-1]<'0' || before[before.Length-1]>'9' ||
            tail==null || tail.Length!=1 || peer==null || peer.Length!=1)return null;
        char symbol=tail[0];
        if(!char.IsLower(symbol) || "аосу".IndexOf(symbol)>=0)return null;
        int shape=CyrillicShapes.IndexOf(symbol);
        if(shape<0 || LatinShapes[shape]!=peer[0])return null;
        int letters=0;
        foreach(char c in before){
            if(Latin(c))letters++;
            else if(c<'0' || c>'9')return null;
        }
        if(letters<3)return null;
        Rect a=left.Bounds,b=right.Bounds;
        if(a.IsEmpty || b.IsEmpty || b.Left<=a.Left)return null;
        double height=Math.Min(a.Height,b.Height),gap=b.Left-a.Right;
        double common=Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top);
        // OCR boxes are rounded to pixels and a descender can extend below the next glyph.
        if(gap<-.75 || gap>Math.Ceiling(Math.Min(4,.35*height)) || common<.75*height ||
            Math.Abs(a.Bottom-b.Bottom)>.4*height+.5)return null;
        return before+peer;
    }

    internal static OcrWord ScriptCandidate(OcrWord original){
        if(string.IsNullOrEmpty(original.Text))return null;
        int first,last;
        Core(original.Text,out first,out last);
        int latin,cyrillic;
        if(!Alphabets(original.Text,first,last,out latin,out cyrillic))return null;
        int minority=Math.Min(latin,cyrillic);
        if(minority<1 || minority>2 || Math.Max(latin,cyrillic)<3)return null;
        string foreign=latin>cyrillic?CyrillicShapes:LatinShapes;
        string native=latin>cyrillic?LatinShapes:CyrillicShapes;
        var text=original.Text.ToCharArray();
        for(int i=first;i<last;i++){
            if(latin>cyrillic?Latin(text[i]):Cyrillic(text[i]))continue;
            int shape=foreign.IndexOf(text[i]);
            if(shape<0)return null;
            text[i]=native[shape];
        }
        return new OcrWord{Text=new string(text),Bounds=original.Bounds,Line=original.Line,Rotated=original.Rotated};
    }

    // A rising stroke to the left of the stem distinguishes many ones from vertical letters.
    // Abstain on joined ink, short strokes, and fonts where this evidence is inconclusive.
    internal static char Stem(BitmapSource frame,OcrWord word,int index){
        var edges=word.GlyphEdges;
        if(edges==null || edges.Length!=word.Text.Length+1 || word.Rotated)return '?';
        var b=word.Bounds;
        int x=(int)Math.Round(b.Left+edges[index]*b.Width),y=(int)Math.Floor(b.Top)-2;
        int w=(int)Math.Round(b.Left+edges[index+1]*b.Width)-x,h=(int)Math.Ceiling(b.Bottom)+2-y;
        if(w<2 || w>60 || h<10 || h>84 || x<1 || x+w>=frame.PixelWidth || y<0 || y+h>frame.PixelHeight)return '?';
        var crop=new CroppedBitmap(frame,new Int32Rect(x-1,y,w+2,h));
        var gray=new FormatConvertedBitmap(crop,System.Windows.Media.PixelFormats.Gray8,null,0);
        var data=new byte[(w+2)*h];gray.CopyPixels(data,w+2,0);
        var ink=new double[h,w+2];var projection=new double[w+2];
        double peak=0;
        for(int col=0;col<w+2;col++){
            double background=(data[col]+data[data.Length-w-2+col])*.5;
            for(int row=1;row<h-1;row++){
                double v=Math.Abs(data[row*(w+2)+col]-background);
                ink[row,col]=v;projection[col]=Math.Max(projection[col],v);
                if(col>0 && col<=w)peak=Math.Max(peak,v);
            }
        }
        if(peak<40 || Math.Min(projection[0],projection[1])>.33*peak ||
            Math.Min(projection[w],projection[w+1])>.33*peak)return '?';
        int top=h,bottom=0;
        for(int row=1;row<h-1;row++)for(int col=1;col<=w;col++){
            if(ink[row,col]<=.14*peak)continue;
            top=Math.Min(top,row);bottom=Math.Max(bottom,row+1);
        }
        int height=bottom-top;
        if(height<Math.Max(6,(h-4)*.68) || top-2>Math.Max(1,(h-4)*.18))return '?';
        int middle=top+height*2/5,tail=top+height*3/4,stem=1;
        var shaft=new double[w+1];
        var samples=new double[tail-middle];
        for(int col=1;col<=w;col++){
            for(int row=middle;row<tail;row++)samples[row-middle]=ink[row,col];
            Array.Sort(samples);
            shaft[col]=(samples[samples.Length/2]+samples[(samples.Length-1)/2])*.5;
            if(shaft[col]>shaft[stem])stem=col;
        }
        if(shaft[stem]<.5*peak)return '?';
        int solid=0;
        for(int row=top;row<tail;row++)if(ink[row,stem]>.25*peak)solid++;
        if(solid<.8*(tail-top))return '?';
        double first=0,later=0,right=0,belowCap=0;
        for(int row=top;row<=middle;row++){
            double l=0,r=0;
            for(int col=1;col<=w;col++){
                double extra=Math.Max(0,ink[row,col]-shaft[col])/peak;
                if(col<stem)l+=extra;
                if(col>stem)r+=extra;
            }
            if(row==top)first=l;else later=Math.Max(later,l);
            if(row>=top+Math.Max(1,height/5))belowCap=Math.Max(belowCap,l);
            right=Math.Max(right,r);
        }
        if(later>1 && later-first>.65 && right<.9)return '1';
        if(right<=.45 && (Math.Max(first,later)<=.45 || first>1.5 && belowCap<.35))return 'l';
        return '?';
    }

    internal static string CheckStems(BitmapSource frame,OcrWord word,string candidate){
        if(candidate==null || candidate.Length!=word.Text.Length)return candidate;
        char[] result=null;
        for(int i=0;i<candidate.Length;i++){
            if(word.Text[i]!='1' || candidate[i]!='l' && candidate[i]!='I')continue;
            if(Stem(frame,word,i)!='1')continue;
            if(result==null)result=candidate.ToCharArray();
            result[i]='1';
        }
        return result==null?candidate:new string(result);
    }

    static bool TinyDigitPeer(OcrWord original,OcrWord alternative){
        string before=original.Text,after=alternative.Text;
        if(original.Rotated || alternative.Rotated || original.Bounds.Height>14 || original.Bounds.Width>160 || before.Length!=after.Length ||
            before.Length<5 || !TitleCase(after,0,after.Length) || !Latin(after[0]))return false;
        int differences=0;
        bool descender=false;
        for(int i=0;i<before.Length;i++){
            if(!Latin(after[i]))return false;
            if(before[i]==after[i])continue;
            int similar="019".IndexOf(before[i]);
            if(i==0 || i+1==before.Length || similar<0 || "olg"[similar]!=after[i])return false;
            differences++;
            descender|=before[i]=='9';
        }
        return differences>=2 && descender;
    }

    internal static string Confirm(BitmapSource frozen,OcrWord original,OcrWord alternative,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(!CanConfirm(original,alternative))return null;
        float[] scores;
        string recognized=PaddleOcr.Read(frozen,original.Bounds,token,out scores);
        string confirmed=ConfirmedText(original,alternative,recognized,scores);
        // Both the peer and Paddle can normalize real old-style digits into letters.
        if(confirmed!=null && TinyDigitPeer(original,alternative) &&
            !LocalOcr.VerifyTinyPeer(frozen,original.Bounds,confirmed,token))return null;
        return CheckStems(frozen,original,confirmed);
    }

    internal static bool CanConfirm(OcrWord original,OcrWord alternative){
        if(!IsAmbiguous(original,alternative))return false;
        int start,end;
        Core(alternative.Text,out start,out end);
        return PreservesDigits(original,alternative,start,end);
    }

    internal static string ConfirmedText(OcrWord original,OcrWord alternative,string recognized,float[] scores){
        if(recognized==null)return null;
        int start,end,localStart,localEnd;
        Core(alternative.Text,out start,out end);
        Core(recognized,out localStart,out localEnd);
        if(end-start!=localEnd-localStart || string.CompareOrdinal(alternative.Text,start,recognized,localStart,end-start)!=0)return null;
        if(!PreservesDigits(original,alternative,start,end))return null;
        for(int i=start;i<end;i++){
            char before=original.Text[i],after=alternative.Text[i];
            if(before==after || !char.IsDigit(before) && !char.IsDigit(after))continue;
            int at=localStart+i-start;
            if(scores==null || at>=scores.Length || !(scores[at]>=.98f))return null;
        }
        return alternative.Text;
    }

    static bool PreservesDigits(OcrWord original,OcrWord alternative,int start,int end){
        // The recognizer often normalizes lowercase identifiers to dictionary words even at high scores.
        for(int i=start;i<end;i++){
            if(char.IsDigit(original.Text[i]) && !char.IsDigit(alternative.Text[i]))return TitleCase(alternative.Text,start,end);
        }
        return true;
    }

    static bool TitleCase(string text,int start,int end){
        if(!char.IsUpper(text[start]))return false;
        for(int i=start+1;i<end;i++)if(!char.IsLower(text[i]))return false;
        return true;
    }
}

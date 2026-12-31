using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class HybridOcrTest {
    static OcrWord Word(string text,double x=24,double y=42){
        return new OcrWord{Text=text,Bounds=new Rect(x,y,65,18),Line=0};
    }

    static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}

    static void Rules(){
        var digit=Word("wa1nut");var letter=Word("walnut");
        var titleDigit=Word("Wa1nut");var titleLetter=Word("Walnut");
        var scores=Enumerable.Repeat(.995f,6).ToArray();
        Check(OcrAgreement.IsAmbiguous(digit,letter) && OcrAgreement.IsAmbiguous(letter,digit),"l and 1 must be considered symmetrically");
        Check(OcrAgreement.ConfirmedText(digit,letter,"walnut",scores)==null &&
            OcrAgreement.ConfirmedText(letter,digit,"wa1nut",scores)=="wa1nut","Preserve lowercase identifiers and accept a supported digit");
        Check(!OcrAgreement.CanConfirm(digit,letter) && OcrAgreement.CanConfirm(letter,digit),"Skip inference if the candidate would remove a lowercase identifier digit");
        Check(OcrAgreement.ConfirmedText(titleDigit,titleLetter,"Walnut",scores)=="Walnut" &&
            OcrAgreement.ConfirmedText(titleLetter,titleDigit,"Wa1nut",scores)=="Wa1nut","Allow a strong title case disagreement in either direction");
        var uncertain=(float[])scores.Clone();uncertain[2]=.95f;
        Check(OcrAgreement.ConfirmedText(titleDigit,titleLetter,"Walnut",uncertain)==null &&
            OcrAgreement.ConfirmedText(titleLetter,titleDigit,"Wa1nut",uncertain)==null,"Check the probability at the changed character, not the word average");
        foreach(string other in new[]{null,"Wa1nut","walnut","Walnvt","Wаlnut","Walnut again"})
            Check(OcrAgreement.ConfirmedText(titleDigit,titleLetter,other,scores)==null,"Keep Windows when confirmation disagrees: "+other);
        Check(OcrAgreement.IsAmbiguous(Word("c0balt"),Word("cobalt")) &&
            OcrAgreement.IsAmbiguous(Word("cobalt"),Word("c0balt")),"o and 0 must be considered symmetrically");
        Check(OcrAgreement.IsAmbiguous(Word("pотор"),Word("ротор")) &&
            OcrAgreement.IsAmbiguous(Word("лампa"),Word("лампа")),"One stray alphabet in a coherent word");
        Check(OcrAgreement.IsAmbiguous(Word("peплика"),Word("реплика")),"Two stray glyphs with five native letters");
        Check(!OcrAgreement.IsAmbiguous(Word("ротор"),Word("pотор")) &&
            !OcrAgreement.IsAmbiguous(Word("лампа"),Word("лампa")),"Keep the coherent script");
        Check(!OcrAgreement.IsAmbiguous(Word("opa"),Word("ора")),"The entire word can be a different alphabet");
        var quotedDigit=Word("«Wa1nut»,");var quotedLetter=Word("«Walnut»,");
        Check(OcrAgreement.IsAmbiguous(quotedDigit,quotedLetter) &&
            OcrAgreement.ConfirmedText(quotedDigit,quotedLetter,"Walnut",scores)=="«Walnut»,","Preserve shared punctuation even if the model omits it");
        Check(!OcrAgreement.IsAmbiguous(Word("wa1nut,"),Word("walnut.")),"Windows must agree about surrounding punctuation");
        Check(!OcrAgreement.IsAmbiguous(Word("1aminate"),Word("laminate")) &&
            !OcrAgreement.IsAmbiguous(Word("chape1"),Word("chapel")),"Keep digits at identifier boundaries");
        Check(OcrAgreement.IsAmbiguous(Word("Iake"),Word("lake")),"Letter ambiguity can occur at the word boundary");
        Check(OcrAgreement.ScriptCandidate(Word("peплика")).Text=="реплика" &&
            OcrAgreement.ScriptCandidate(Word("Cоbalt")).Text=="Cobalt","A dominant alphabet can supply an additional candidate without a second Windows language");
        Check(OcrAgreement.ScriptCandidate(Word("СМЕТА"))==null && OcrAgreement.ScriptCandidate(Word("pа"))==null &&
            OcrAgreement.ScriptCandidate(Word("clоud.json"))==null,"Keep whole-script homographs, short labels and file names");
        var peer=Word("НЕЕР,");peer.PeerText="HELP,";
        Check(OcrAgreement.LineCandidate(peer),"Line consensus can distinguish a coherent alternate alphabet");
        peer.PeerText="HELP.";
        Check(!OcrAgreement.LineCandidate(peer),"Line candidate must preserve punctuation");
        peer=Word("СМЕТА");peer.PeerText="CMETA";
        Check(!OcrAgreement.LineCandidate(peer),"Visually identical words across alphabets are ambiguous");
        peer=Word("таблo");peer.PeerText="табло";
        Check(OcrAgreement.LineCandidate(peer),"A clean alternative must follow the original dominant alphabet");
        peer=Word("board");peer.PeerText="boаrd";
        Check(!OcrAgreement.LineCandidate(peer),"Reject an internally mixed alternative");
        peer=Word("wa1nut");peer.PeerText="walnut";
        Check(!OcrAgreement.LineCandidate(peer),"No line-only digit correction");
        var prefix=Word("Mod3");prefix.Bounds=new Rect(40,22,45,17);
        var suffix=Word("е");suffix.Bounds=new Rect(88,29,8,10);suffix.PeerText="e";
        Check(OcrAgreement.JoinCandidate(prefix,suffix)=="Mod3e","A tightly aligned split can preserve an exact digit");
        suffix.PeerText="c";
        Check(OcrAgreement.JoinCandidate(prefix,suffix)==null,"The other Windows language must corroborate the suffix shape");
        suffix.PeerText="e";suffix.Bounds.Offset(3,0);
        Check(OcrAgreement.JoinCandidate(prefix,suffix)==null,"Keep a visible interword gap");
        suffix.Bounds=new Rect(88,34,8,10);
        Check(OcrAgreement.JoinCandidate(prefix,suffix)==null,"Keep a word on a different baseline");
        suffix.Bounds=new Rect(88,29,8,10);suffix.Text="о";suffix.PeerText="o";
        Check(OcrAgreement.JoinCandidate(prefix,suffix)==null,"Keep a standalone preposition");
        suffix.Text="Е";suffix.PeerText="E";
        Check(OcrAgreement.JoinCandidate(prefix,suffix)==null,"Keep a standalone initial");
        suffix.Text="е";suffix.PeerText="e";prefix.Text="@Mod3";
        Check(OcrAgreement.JoinCandidate(prefix,suffix)==null,"Keep technical prefixes intact");
        Check(!OcrAgreement.IsAmbiguous(Word("B01T"),Word("BOLT")),"Only a single character may change");
        Check(OcrAgreement.IsAmbiguous(Word("WaIIet"),Word("Wallet")),"Two corresponding narrow letters may be compared");
        var initialCase=Word("Архив");
        Check(OcrAgreement.IsAmbiguous(initialCase,Word("архив")) && OcrAgreement.IsAmbiguous(Word("mINUTE"),Word("Minute")) &&
            !OcrAgreement.IsAmbiguous(Word("API_KEY"),Word("Api_Key")),"Allow case-only disagreement within one alphabetical word");
        Check(OcrAgreement.ConfirmedText(initialCase,Word("архив"),"архив",null)=="архив" &&
            OcrAgreement.ConfirmedText(initialCase,Word("архив"),"Архив",null)==null,"Case repair also requires an exact model match");
        Check(!OcrAgreement.IsAmbiguous(Word("41mx"),Word("4lmx")),"Keep series identifiers with multiple digits");
        var tinyDigit=Word("B009ie");var tinyLetter=Word("Boogie");
        Check(!OcrAgreement.CanConfirm(tinyDigit,tinyLetter),"Repeated digits in ordinary-sized text are not a tiny-text candidate");
        tinyDigit.Bounds.Height=tinyLetter.Bounds.Height=12;
        Check(OcrAgreement.CanConfirm(tinyDigit,tinyLetter),"A physically aligned tiny word may be rechecked");
        tinyLetter.Bounds.Offset(30,0);
        Check(!OcrAgreement.CanConfirm(tinyDigit,tinyLetter),"Tiny-text confirmation must refer to the original word");
        Check(!OcrAgreement.IsAmbiguous(Word("r0tor.example"),Word("rotor.example")) &&
            !OcrAgreement.IsAmbiguous(Word("qa@r0tor.example"),Word("qa@rotor.example")),"Keep technical tokens intact");
        Check(!OcrAgreement.IsAmbiguous(digit,Word("walnut",50,42)) &&
            !OcrAgreement.IsAmbiguous(digit,Word("walnut",24,55)),"Never compare different physical words");
        Check(!OcrAgreement.IsAmbiguous(Word("glacier"),Word("glasier")),"Ordinary spelling difference");
        var labels=new List<OcrWord>{Word("Restore"),Word("session",96)};
        var agreed=LocalOcr.Merge(labels,new List<OcrWord>{Word("Restore"),Word("session",96)});
        var range=OcrSelection.Select(agreed,new Point(26,48),new Point(154,48),true);
        Check(range.Count==2 && OcrSelection.Agreed(range) && !OcrSelection.NeedsConfirmation(range),
            "Two aligned languages already agree about the highlighted words");
        labels[1].Agreed=false;
        Check(!OcrSelection.Agreed(range) && OcrSelection.NeedsConfirmation(range),"A missing peer is not agreement");
        var homograph=Word("те");homograph.PeerText="me";
        Check(OcrAgreement.LineToken(null,homograph,"me",.998f,false,false,()=>false)=="те" &&
            OcrAgreement.LineToken(null,homograph,"me",.998f,false,true,()=>false)=="me","An English context must support a cross-script change");
        var lostCase=Word("журнал");
        var series=Word("ст-2345");
        Check(OcrAgreement.LineToken(null,series,"СТ-2345",.99f,false,false,()=>false)=="СТ-2345" &&
            OcrAgreement.LineToken(null,series,"СТ-2345",.7f,false,false,()=>false)==series.Text &&
            OcrAgreement.LineToken(null,series,"CT-2345",.99f,false,true,()=>false)==series.Text &&
            OcrAgreement.LineToken(null,series,"СТ-2345",.99f,true,false,()=>false)==series.Text,
            "Only restore a confident ID prefix in its own script outside protected tokens");
        var serial=Word("АК-1О1");
        var lower=Word("мд-5З42");
        Check(OcrAgreement.LineToken(null,lower,"МД-5342",.99f,false,false,()=>false)=="МД-5342" &&
            OcrAgreement.LineToken(null,lower,"МД-5342",.96f,false,false,()=>false)==lower.Text &&
            OcrAgreement.LineToken(null,lower,"MD-5342",.99f,false,false,()=>false)==lower.Text,
            "Restore case with a strong reading of the same alphabet");
        var ring=Word("тк-38О4");ring.RoundLetter=true;
        Check(OcrAgreement.LineToken(null,ring,"ТК-3804",.99f,false,false,()=>false)=="ТК-38О4" &&
            OcrAgreement.LineToken(null,ring,"ТК-3804",.96f,false,false,()=>false)==ring.Text &&
            OcrAgreement.LineToken(null,ring,"TK-3804",.99f,false,false,()=>false)==ring.Text &&
            OcrAgreement.LineToken(null,ring,"ТК-3807",.99f,false,false,()=>false)==ring.Text,
            "Keep a confirmed letter while correcting only the case of an independently verified prefix");
        var mono=Word("мк-7ее1.");
        Check(OcrAgreement.LineToken(null,mono,"МК-7001.",.99f,false,false,()=>false)==mono.Text &&
            OcrAgreement.LineToken(null,mono,"МК-7001.",.96f,false,false,()=>false)==mono.Text &&
            OcrAgreement.LineToken(null,mono,"МК-7002.",.99f,false,false,()=>false)==mono.Text &&
            OcrAgreement.LineToken(null,mono,"MK-7001.",.99f,false,false,()=>false)==mono.Text,
            "Do not reinterpret a literal Cyrillic е using line confidence alone");
        var slashed=Word("ВП-596");
        Check(OcrAgreement.LineToken(null,slashed,"ВП-506",.99f,false,false,()=>true)==slashed.Text,
            "No digit replacement without a visible slash");
        slashed.ZeroCandidate="ВП-506";
        Check(OcrAgreement.LineToken(null,slashed,"ВП-506",.99f,false,false,()=>false)=="ВП-506" &&
            OcrAgreement.LineToken(null,slashed,"ВП-500",.99f,false,false,()=>true)==slashed.Text &&
            OcrAgreement.LineToken(null,slashed,"ВП-506",.60f,false,false,()=>true)==slashed.Text &&
            OcrAgreement.LineToken(null,slashed,"ВП-506",.99f,true,false,()=>true)==slashed.Text,
            "Only accept the pixel-supported reading with independent agreement");
        Check(OcrAgreement.LineToken(null,serial,"АК-101",.99f,false,false,()=>false)=="АК-101" &&
            OcrAgreement.LineToken(null,serial,"АК-101",.8f,false,false,()=>false)==serial.Text &&
            OcrAgreement.LineToken(null,serial,"АК-102",.99f,false,false,()=>false)==serial.Text &&
            OcrAgreement.LineToken(null,serial,"АК-101",.99f,true,false,()=>false)==serial.Text,
            "Preserve digits and technical tokens when checking a Cyrillic ID");
        Check(OcrAgreement.LineToken(null,lostCase,"Журнал",.999f,false,false,()=>false)=="Журнал" &&
            OcrAgreement.LineToken(null,lostCase,"Журнал",.7f,false,false,()=>true)=="журнал","Need strong evidence to restore a capital");
        var noise=Word("paсket");
        Check(OcrAgreement.LineToken(null,noise,"packet",.99f,false,true,()=>false)==noise.Text &&
            OcrAgreement.LineToken(null,noise,"packet",.99f,false,true,()=>true)=="packet" &&
            OcrAgreement.LineToken(null,noise,"packet",.99f,true,true,()=>true)==noise.Text,"Require a corroborating crop and protect addresses");
        var id=Word("code7O3");
        Check(OcrAgreement.LineToken(null,id,"code703",.999f,false,false,()=>false)==id.Text &&
            OcrAgreement.LineToken(null,id,"code703",.999f,false,false,()=>true)=="code703" &&
            OcrAgreement.LineToken(null,id,"code708",.999f,false,false,()=>true)==id.Text,"Check a numeric run and preserve confirmed digits");
        var one=Word("sl1de");one.PeerText="sllde";
        Check(OcrAgreement.LineToken(null,one,"sllde",.999f,false,true,()=>true)==one.Text,"A language model cannot erase an unsupported digit");
        var mail=Word("team@offlce");mail.PeerText="team@office";
        var dot=Word(".",91);dot.Bounds.Width=3;
        var tail=Word("пет",97);tail.PeerText="net";
        var group=new List<OcrWord>{mail,dot,tail};
        Check(LocalOcr.CompactToken(group,"team@office.net") && !LocalOcr.CompactToken(group,"admin@office.net"),
            "Only join fragments supported by the corresponding Windows words");
        tail.Bounds.Offset(16,0);
        Check(!LocalOcr.CompactToken(group,"team@office.net"),"Keep visible gaps");
        var stop=new CancellationToken(true);
        try{
            OcrAgreement.Confirm(null,digit,letter,stop);
        }catch(OperationCanceledException){
            Console.WriteLine("PASS hybrid agreement: symmetric letters/digits, exact corroboration, script, geometry, technical tokens and cancellation");
            return;
        }
        throw new InvalidOperationException("Cancellation must skip local inference");
    }

    sealed class Target {
        internal string Text,Group,Partial;
        internal Rect Area;
        internal Point First,Last,PartialFirst,PartialLast;
    }

    sealed class Counts {
        internal int Total,Windows,Hybrid,Direct,Disputed,Gained,Lost,PartialWindows,PartialHybrid,PartialGained,PartialLost;
    }

    static List<Target> Targets(){
        var targets=new List<Target>();
        foreach(string word in new[]{"walnut","velvet","glacier","atlas","sterling","magnolia","sleek","blossom"}){
            targets.Add(new Target{Text=word,Group="l"});
            int at=word.IndexOf('l');
            targets.Add(new Target{Text=word.Substring(0,at)+"1"+word.Substring(at+1),Group="1"});
        }
        foreach(string word in new[]{"cobalt","rotor","boiler","moment"}){
            targets.Add(new Target{Text=word,Group="o"});
            int at=word.IndexOf('o');
            targets.Add(new Target{Text=word.Substring(0,at)+"0"+word.Substring(at+1),Group="0"});
        }
        foreach(string word in new[]{"Harlequin","Jubilee","Flannel","Blizzard","Aloe","Paddle"}){
            targets.Add(new Target{Text=word,Group="title-l"});
            int at=word.IndexOf('l');
            targets.Add(new Target{Text=word.Substring(0,at)+"1"+word.Substring(at+1),Group="title-1"});
        }
        foreach(string word in new[]{"paздел","север","облако","контур","QA-001","ro1l.invalid","rev1.0.8","cache\\slice.txt"})
            targets.Add(new Target{Text=word,Group="other"});
        foreach(string phrase in new[]{"Сверить список поездок","Meeting notes saved","Сохранить резервную копию",
            "Muted by the host","Видео готово к просмотру","Код версии v0.08"})
            targets.Add(new Target{Text=phrase,Group="phrases"});
        return targets;
    }

    static Point Middle(Rect bounds){return new Point(bounds.Left+bounds.Width*.5,bounds.Top+bounds.Height*.5);}

    static BitmapSource Render(IList<Target> targets,string font,int px,bool dark){
        int step=px+10;
        var visual=new DrawingVisual();
        var backdrop=dark?new SolidColorBrush(Color.FromRgb(24,28,38)):Brushes.White;
        var ink=dark?Brushes.WhiteSmoke:Brushes.Black;
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(backdrop,null,new Rect(0,0,820,step*targets.Count+22));
            for(int i=0;i<targets.Count;i++){
                string prefix=i%2==0?"Архив ":"Проверить ";
                var target=targets[i];
                var point=new Point(24,9+i*step);
                var text=new FormattedText(prefix+target.Text+" готов к работе",CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,new Typeface(font),px,ink,1);
                dc.DrawText(text,point);
                int end=prefix.Length+target.Text.Length-1;
                target.Area=text.BuildHighlightGeometry(point,prefix.Length,target.Text.Length).Bounds;
                target.First=Middle(text.BuildHighlightGeometry(point,prefix.Length,1).Bounds);
                target.Last=Middle(text.BuildHighlightGeometry(point,end,1).Bounds);
                target.PartialFirst=Middle(text.BuildHighlightGeometry(point,1,1).Bounds);
                target.PartialLast=Middle(text.BuildHighlightGeometry(point,end-1,1).Bounds);
                target.Partial=prefix.Substring(1)+target.Text.Substring(0,target.Text.Length-1);
                if(i%4==0)dc.DrawText(new FormattedText("Остаток 20",CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,new Typeface(font),px,ink,1),new Point(530,point.Y));
            }
        }
        var frame=new RenderTargetBitmap(820,step*targets.Count+22,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);frame.Freeze();return frame;
    }

    static string TimeRange(List<double> samples){
        if(samples.Count==0)return "n=0";
        samples.Sort();
        return string.Format(CultureInfo.InvariantCulture,"n={0} p50={1:F1}ms p95={2:F1}ms",
            samples.Count,samples[(samples.Count-1)/2],samples[(int)Math.Ceiling(samples.Count*.95)-1]);
    }

    static void Raster(){
        if(!LocalOcr.Languages.Contains("ru") || !LocalOcr.Languages.Contains("en")){
            Console.WriteLine("SKIP: ru and en Windows OCR are required");return;
        }
        var targets=Targets();
        var groups=targets.Select(t=>t.Group).Distinct().ToDictionary(group=>group,group=>new Counts());
        var times=new List<double>();var windowsTimes=new List<double>();var confirmations=new List<double>();
        double cold=-1;bool modelAnswered=false;
        foreach(string font in new[]{"Tahoma","Verdana","Lucida Console"})
        foreach(int px in new[]{12,16,23})
        foreach(bool dark in new[]{false,true}){
            var frame=Render(targets,font,px,dark);
            var elapsed=Stopwatch.StartNew();
            var words=LocalOcr.Read(frame,CancellationToken.None).GetAwaiter().GetResult();
            windowsTimes.Add(elapsed.Elapsed.TotalMilliseconds);
            foreach(var target in targets){
                var region=target.Area;
                var found=words.Where(w=>region.Contains(new Point(w.Bounds.Left+w.Bounds.Width*.5,w.Bounds.Top+w.Bounds.Height*.5))).ToList();
                string direct=null;
                var score=groups[target.Group];
                var picked=OcrSelection.Select(words,target.First,target.Last,true);
                string original=OcrSelection.Readable(picked);
                elapsed.Restart();
                string selected=OcrSelection.Readable(OcrSelection.Confirm(frame,picked,CancellationToken.None));
                if(OcrSelection.NeedsConfirmation(picked))confirmations.Add(elapsed.Elapsed.TotalMilliseconds);
                var part=OcrSelection.Select(words,target.PartialFirst,target.PartialLast,false);
                bool partialWindows=OcrSelection.Readable(part)==target.Partial;
                bool partialHybrid=OcrSelection.Readable(OcrSelection.Confirm(frame,part,CancellationToken.None))==target.Partial;
                if(partialWindows)score.PartialWindows++;
                if(partialHybrid)score.PartialHybrid++;
                if(!partialWindows && partialHybrid)score.PartialGained++;
                if(partialWindows && !partialHybrid)score.PartialLost++;
                if(found.Count==1){
                    var word=found[0];
                    elapsed.Restart();
                    direct=PaddleOcr.Read(frame,word.Bounds,CancellationToken.None);
                    if(cold<0)cold=elapsed.Elapsed.TotalMilliseconds;else times.Add(elapsed.Elapsed.TotalMilliseconds);
                    modelAnswered|=direct!=null;
                    if(OcrAgreement.IsAmbiguous(word,word.Alternative))score.Disputed++;
                }
                score.Total++;
                if(original==target.Text)score.Windows++;
                if(selected==target.Text)score.Hybrid++;
                if(direct==target.Text)score.Direct++;
                if(original!=target.Text && selected==target.Text)score.Gained++;
                if(original==target.Text && selected!=target.Text){
                    score.Lost++;
                    Console.WriteLine("LOSS group={0}, {1} {2}px {3}, {4} -> {5}",target.Group,font,px,dark?"dark":"light",original,selected);
                }
            }
        }
        Check(modelAnswered,"Packaged local OCR did not return text on any test crop");
        foreach(var pair in groups){
            var score=pair.Value;
            Console.WriteLine("{0} n={1} Windows={2} hybrid={3} model-on-one-word={4} disputed={5} gained={6} lost={7}; partial={8}->{9} gained={10} lost={11}",
                pair.Key,score.Total,score.Windows,score.Hybrid,score.Direct,score.Disputed,score.Gained,score.Lost,
                score.PartialWindows,score.PartialHybrid,score.PartialGained,score.PartialLost);
        }
        Console.WriteLine("Synthetic held-out frames: Windows {0}; eligible selection {1}; first independent model read {2:F1}ms; repeats {3}",
            TimeRange(windowsTimes),TimeRange(confirmations),cold,TimeRange(times));
    }

    static void TinyRasterCase(string pixels,string digits,string letters,string font,int size,bool dark,Rect box){
        var visual=new DrawingVisual();
        var foreground=dark?Brushes.White:Brushes.Black;
        var background=dark?Brushes.Black:Brushes.White;
        using(var draw=visual.RenderOpen()){
            draw.DrawRectangle(background,null,new Rect(0,0,192,42));
            draw.DrawText(new FormattedText("Find "+pixels+" in App",CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,new Typeface(font),size,foreground,1),new Point(8,10));
        }
        var frame=new RenderTargetBitmap(192,42,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);frame.Freeze();
        var original=new OcrWord{Text=digits,Bounds=box};
        var peer=new OcrWord{Text=letters,Bounds=box};
        var token=CancellationToken.None;
        float[] scores;
        var model=PaddleOcr.Read(frame,box,token,out scores);
        Check(OcrAgreement.CanConfirm(original,peer) && OcrAgreement.ConfirmedText(original,peer,model,scores)==letters,
            "Fixture must pass the peer and model checks: "+pixels);
        string result=OcrAgreement.Confirm(frame,original,peer,token)??digits;
        Check(result==pixels,"Tiny-word confirmation changed the visible text: "+pixels+" -> "+result);
        Console.WriteLine("PASS tiny pixels {0} with seeded Windows reads {1} / {2}",pixels,digits,letters);
    }

    static void TinyRaster(){
        if(!LocalOcr.Languages.Contains("ru")){
            Console.WriteLine("SKIP tiny pixels: Russian Windows OCR is required");return;
        }
        TinyRasterCase("Boogie","B009ie","Boogie","Segoe UI",12,false,new Rect(35,14,36,12));
        TinyRasterCase("Dogger","D099er","Dogger","Segoe UI",12,false,new Rect(35,14,39,12));
        TinyRasterCase("Joggle","J099le","Joggle","Segoe UI",12,false,new Rect(34,14,34,12));
        TinyRasterCase("B009ie","B009ie","Boogie","Georgia",12,false,new Rect(36,11,38,12));
        TinyRasterCase("B009ie","B009ie","Boogie","Georgia",14,true,new Rect(41,12,44,14));
    }

    static string EdgeRasterCase(string pixels,string windows,string peer,string font,bool dark){
        var visual=new DrawingVisual();
        var point=new Point(12,12);
        var text=new FormattedText(pixels,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(font),
            22,dark?Brushes.White:Brushes.Black,1);
        using(var draw=visual.RenderOpen()){
            draw.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,210,50));
            draw.DrawText(text,point);
        }
        var frame=new RenderTargetBitmap(210,50,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);frame.Freeze();
        var word=new OcrWord{Text=windows,PeerText=peer,Bounds=text.BuildGeometry(point).Bounds};
        return OcrSelection.Confirm(frame,new List<OcrWord>{word},CancellationToken.None)[0].Text;
    }

    static OcrWord Ink(DrawingContext draw,string pixels,string reading,int line,double x,double baseline,Brush color,string font){
        var text=new FormattedText(pixels,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(font),18,color,1);
        var local=text.BuildGeometry(new Point()).Bounds;
        var at=new Point(x-local.Left,baseline-local.Bottom);
        var glyphs=text.BuildGeometry(at);
        draw.DrawGeometry(color,null,glyphs);
        return new OcrWord{Text=reading,Bounds=glyphs.Bounds,Line=line};
    }

    static List<OcrWord> FragmentRow(string kind,string font,bool dark,out BitmapSource frame){
        var result=new List<OcrWord>();
        var visual=new DrawingVisual();
        var ink=dark?Brushes.White:Brushes.Black;
        using(var draw=visual.RenderOpen()){
            draw.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,320,100));
            string fragment=kind=="embedded"?"e•me":kind=="marker"?"•":kind=="initial"?"a.":"eme";
            string reading=kind=="marker" || kind=="initial"?fragment:"e•me";
            var left=Ink(draw,"Lex","Lex",0,20,36,ink,font);
            result.Add(left);
            double x=left.Bounds.Right+(kind=="column"?20:kind=="button"?8:1);
            double y=kind=="next-row"?50:36;
            var tail=Ink(draw,fragment,reading,1,x,y,ink,font);
            result.Add(tail);
            result.Add(Ink(draw,"letters","letters",1,tail.Bounds.Right+5,y,ink,font));
            if(kind=="collision")result.Add(Ink(draw,"X","X",2,tail.Bounds.Right+1,y,ink,font));
            if(kind=="number")tail.Text="1•me";
            if(kind=="list")left.Text="1.";
        }
        var bitmap=new RenderTargetBitmap(320,100,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();frame=bitmap;return result;
    }

    static void EdgeRaster(){
        int signs=0,dots=0,controls=0,joined=0,protectedRows=0;
        foreach(string font in new[]{"Segoe UI","Georgia","Tahoma"})
        foreach(bool dark in new[]{false,true}){
            foreach(var kind in new[]{"positive","embedded","marker","initial","column","button","next-row","collision","number","list"}){
                BitmapSource frame;
                var source=FragmentRow(kind,font,dark,out frame);
                var result=OcrSelection.RecoverScreenFragments(frame,source,CancellationToken.None);
                if(kind!="positive"){
                    Check(result==source,"Merged an independent fragment: "+kind);
                    protectedRows++;
                }else{
                    Check(source.Count==3 && source[0].Text=="Lex" && source[1].Text=="e•me","Mutated selection");
                    if(result.Count==2 && result[0].JoinedFrom==source[0] &&
                        OcrSelection.Blocks(result,paragraphs:true).Single().Text=="Lexeme letters")joined++;
                }
            }
            signs+=EdgeRasterCase("~8,125","-8,125",null,font,dark)=="~8,125"?1:0;
            dots+=EdgeRasterCase("Annual.","AnnuaL","Annual.",font,dark)=="Annual."?1:0;
            foreach(var test in new[]{new[]{"-8,125",null},new[]{"−26.75%",null},new[]{"-2.5%",null},
                new[]{"0f","of"},new[]{"1nt.","Int."},new[]{"AnnuaL","Annual."},new[]{"Cl1ck","Click"},new[]{"11/0","11%"},
                new[]{"lnc.","Inc."},new[]{"ltd.","Itd."},new[]{"a","а"},new[]{"an","ап"}}){
                Check(EdgeRasterCase(test[0],test[0],test[1],font,dark)==test[0],"Corrupted literal "+test[0]+" in "+font);
                controls++;
            }
            Check(EdgeRasterCase("AnnuaL.","AnnuaL","Annual.",font,dark)=="AnnuaL","A real capital before a separate dot must survive");
            controls++;
        }
        Console.WriteLine("Edge OCR raster exact: approximation {0}/6, period {1}/6, protected controls {2}/{2}",signs,dots,controls);
        Console.WriteLine("OCR split words: rejoined {0}/6, protected {1}/54",joined,protectedRows);
        Check(signs>0 && dots>0 && joined>0,"Each addition must recover text from independent synthetic pixels");
    }

    static void TranslationPeerRules(){
        foreach(var example in new[]{
            new[]{"СОРТ","Sort"},new[]{"сорт","SORT"},new[]{"Лист1","Lists"},new[]{"Лист","Lis1"},
            new[]{"Лист","List.exe"},new[]{"Тест","TestFile"},new[]{"Лист","LiSt"},new[]{"Лист","Li-st"}
        }){
            var word=Word(example[0]);word.PeerText=example[1];
            Check(!OcrAgreement.TinyLabelPeer(word),"Identifier treated as a small caption "+example[0]);
        }
        foreach(var example in new[]{
            new[]{"Kuhlung","Kühlung"},new[]{"Strabe","Straße"},new[]{"Stral3e","Straße"},new[]{"F1uss","Fluss"},
            new[]{"Stromauftag","Stromauftrag"},new[]{"Beri-cnung","Beri-chnung"}
        }){
            var word=Word(example[0]);word.PeerText=example[1];
            Check(OcrAgreement.TranslationPeer(word,3)==(example[0]!="Stral3e"),
                "Unexpected German prose candidate "+example[0]);
        }
        foreach(var example in new[]{
            new[]{"node-7","node-T"},new[]{"A5B","ASB"},new[]{"17,5€","17.5€"},
            new[]{"v1.2.7","v1.2.T"},new[]{"F1uss","Fluss"},new[]{"demo.example","demo.exampie"}
        }){
            var word=Word(example[0]);word.PeerText=example[1];
            Check(!OcrAgreement.TranslationPeer(word,0),"A standalone value was considered prose "+example[0]);
        }
        var leading=Word("0nline");leading.PeerText="Online";
        Check(OcrAgreement.TranslationPeer(leading,2) && !OcrAgreement.TranslationPeer(leading,1),
            "Leading zero correction needs surrounding prose");
        foreach(string value in new[]{"0xff","0ABC","0zone-7","0nline42","0.123","0_A1","0ff.exe"}){
            var code=Word(value);code.PeerText="O"+value.Substring(1);
            Check(!OcrAgreement.TranslationPeer(code,4),"Changed a code or number "+value);
        }
        Func<string,float,PaddleLine> raster=(s,score)=>new PaddleLine(leading.Bounds,leading.Bounds,
            s.Select((c,i)=>new PaddleGlyph(c.ToString(),i,i,i+1,i,i+1,i==0?score:1)).ToArray());
        var heading=Word("Iights");heading.PeerText="lights";heading.Bounds=new Rect(0,0,393,161);
        Check(OcrAgreement.TranslationPeer(heading,2) && !OcrAgreement.TranslationPeer(heading,1) &&
            OcrAgreement.ConfirmedTranslationPeer(heading,raster("lights",.995f)) &&
            !OcrAgreement.ConfirmedTranslationPeer(heading,raster("lights",.96f)) &&
            !OcrAgreement.ConfirmedTranslationPeer(heading,raster("Iights",1)),"Ambiguous initial in a large heading");
        foreach(string code in new[]{"Input","Install","Image","IDevice","Iabel2","I-abc","Iog.txt","IO","Ieft/next"}){
            heading.Text=code;heading.PeerText="l"+code.Substring(1);
            Check(!OcrAgreement.TranslationPeer(heading,3),"Reinterpreted a large identifier "+code);
        }
        Check(OcrAgreement.ConfirmedTranslationPeer(leading,raster("Online",.99f)) &&
            !OcrAgreement.ConfirmedTranslationPeer(leading,raster("Online",.95f)) &&
            !OcrAgreement.ConfirmedTranslationPeer(leading,raster("Outline",1)),"Weak or disagreeing zero evidence");
        var joined=Word("0verTheSea");joined.PeerText="OverTheSea";
        Check(OcrAgreement.TranslationPeer(joined,3) && OcrAgreement.ConfirmedTranslationPeer(joined,raster("Over The Sea",1)),
            "Fused Latin words lost verified spaces");
        string ending;
        Check(OcrSelection.FusedWords("walk to the bay","walk","tothe","ay",out ending)=="to the" && ending=="bay" &&
            OcrSelection.FusedWords("walk to the bay","work","tothe","ay",out ending)==null &&
            OcrSelection.FusedWords("walk to the bay","walk","other","ay",out ending)==null &&
            OcrSelection.FusedWords("walk to the bay","walk","tothe","ear",out ending)==null &&
            OcrSelection.FusedWords("walk 10 the bay","walk","tothe","ay",out ending)==null,
            "Fused phrase needs alphabetic readings and matching neighbours");
        bool fused;
        var phrase=new List<OcrWord>{Word("Across"),Word("The"),Word("BlueSkTClear")};
        phrase.Last().PeerText="BlueSkvClear";
        Check(OcrSelection.CaptionCandidate(phrase,out fused) && fused &&
            OcrSelection.CaptionWords(phrase,"Across The Blue Sky Clear",true).Last()=="Blue Sky Clear" &&
            OcrSelection.CaptionWords(phrase,"Across One Blue Sky Clear",true)==null &&
            OcrSelection.CaptionWords(phrase,"Across The Blue Sky Green",true)==null &&
            OcrSelection.CaptionWords(phrase,"Across The Blue Sky 1234",true)==null,
            "Damaged caption needs agreeing anchors, letters and a matching suffix");
        phrase.Last().Text="Node8HostKey";
        Check(!OcrSelection.CaptionCandidate(phrase,out fused),"Numeric identifier considered for splitting");
        var label=new List<OcrWord>{Word("мета"),Word("от"),Word("читки")};
        label[0].PeerText="Menu";label[1].PeerText="of";label[2].PeerText="items";
        Check(OcrSelection.CaptionCandidate(label,out fused) && !fused &&
            OcrSelection.CaptionWords(label,"Menu of items",false).SequenceEqual(new[]{"Menu","of","items"}) &&
            OcrSelection.CaptionWords(label,"Menu of files",false)==null,"Mixed-script label needs a full aligned reading");
        var protectedWord=Word("F1uss");protectedWord.PeerText="Fluss";
        var plate=new[]{new PaddleGlyph("F",0,1,2,0,1,1),new PaddleGlyph("l",2,3,4,1,2,.82f),
            new PaddleGlyph("u",4,5,6,2,3,1),new PaddleGlyph("s",6,7,8,3,4,1),new PaddleGlyph("s",8,9,10,4,5,1)};
        Check(!OcrAgreement.ConfirmedTranslationPeer(protectedWord,new PaddleLine(protectedWord.Bounds,protectedWord.Bounds,plate)),
            "An uncertain glyph overrode a digit");
        var source=new List<OcrWord>{protectedWord};
        bool canceled=false;
        try{OcrSelection.PrepareScreenTranslation(null,source,new CancellationToken(true)).GetAwaiter().GetResult();}
        catch(OperationCanceledException){canceled=true;}
        Check(canceled && source[0].Text=="F1uss","Canceled screen preparation changed the source");
        Console.WriteLine("PASS German screen candidates, protected values, glyph confidence and cancellation");
    }

    static void TranslationPeerRaster(){
        int checkedFrames=0;
        foreach(bool dark in new[]{false,true}){
            var visual=new DrawingVisual();
            var source=new List<OcrWord>();
            using(var draw=visual.RenderOpen()){
                draw.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,440,130));
                var brush=dark?Brushes.White:Brushes.Black;
                source.Add(Ink(draw,dark?"Kuhlung":"Kühlung","Kuhlung",0,24,38,brush,"Segoe UI"));
                source.Add(Ink(draw,dark?"Kühlung":"Kuhlung","Kuhlung",1,24,77,brush,"Segoe UI"));
                source.Add(Ink(draw,"node-7","node-7",2,24,111,brush,"Segoe UI"));
            }
            source[0].PeerText=source[1].PeerText="Kühlung";
            source[2].PeerText="node-T";
            var frame=new RenderTargetBitmap(440,130,96,96,PixelFormats.Pbgra32);
            frame.Render(visual);frame.Freeze();
            PaddleLine available;
            if(!PaddleOcr.TryReadLine(frame,source[0].Bounds,CancellationToken.None,out available))continue;
            var result=OcrSelection.PrepareScreenTranslation(frame,source,CancellationToken.None).GetAwaiter().GetResult();
            int accented=dark?1:0;
            Check(result[accented].Text=="Kühlung" && result[1-accented].Text=="Kuhlung" && result[2].Text=="node-7" &&
                source[accented].Text=="Kuhlung" && result[accented].Bounds==source[accented].Bounds,
                "Screen preparation changed a spelling unsupported by its own pixels");
            var labels=source.Take(2).Select(w=>new OcrWord{Text="Куплунг",PeerText="Kuhlung",Line=w.Line,Bounds=w.Bounds}).ToList();
            Check(OcrSelection.RecoverTinyLabels(frame,labels,CancellationToken.None,2)==labels,
                "An isolated Cyrillic page was transliterated");
            for(int i=0;i<8;i++)labels.Add(Word("Anchor",170+i%3*80,15+i/3*32));
            var fixedLabels=OcrSelection.RecoverTinyLabels(frame,labels,CancellationToken.None,2);
            Check(fixedLabels[1-accented].Text=="Kuhlung" && fixedLabels[accented].Text=="Куплунг" &&
                labels[1-accented].Text=="Куплунг" && fixedLabels[1-accented].Bounds==labels[1-accented].Bounds,
                "A short caption needs matching local pixels and Latin context");
            checkedFrames++;
        }
        Console.WriteLine(checkedFrames==0?"SKIP local model unavailable for German raster":"PASS German raster and unchanged literals in both themes");
    }

    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        try{Rules();TranslationPeerRules();if(args.Contains("--raster")){Raster();TranslationPeerRaster();}
            if(args.Contains("--tiny"))TinyRaster();if(args.Contains("--edges"))EdgeRaster();return 0;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}

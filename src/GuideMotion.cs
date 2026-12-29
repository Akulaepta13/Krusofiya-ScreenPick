using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    // All positions refer to the 1120 × 630 practice photo, never to the user's screen.
    sealed class GuideMotion : FrameworkElement {
        static readonly Rect Screen=new Rect(0,0,1120,630), Peak=new Rect(61,66,456,288), Wide=new Rect(58,48,880,484);
        static readonly Point Rest=new Point(796,477);
        static readonly int[] Ends={2930,6800,3300,3620,3540,3310,7430};
        readonly BitmapSource photo;
        readonly bool effects;
        readonly double lightLevel;
        readonly EdgeLight light=new EdgeLight{Width=1120,Height=630};
        readonly Selection area=new Selection{Width=1120,Height=630};
        readonly Border shade=new Border{Width=1120,Height=630,Opacity=0,Background=Dark};
        readonly DrawingVisual drawing=new DrawingVisual();
        readonly Stopwatch watch=new Stopwatch();
        readonly ImageBrush crop;
        readonly GuideToolbar bar;
        readonly ImageBrush wide;
        BitmapSource[] poses;
        static readonly Brush Carmine=Paint(223,49,71);
        readonly ScaleTransform progress;
        readonly Brush spectrum;
        readonly Geometry[] tools;
        readonly Dictionary<string,FormattedText> captions=new Dictionary<string,FormattedText>();
        static readonly Typeface Font=new Typeface("Segoe UI Semibold");
        static readonly Brush Dark=Paint(16,24,42), Glass=new LinearGradientBrush(Color.FromRgb(27,48,71),Color.FromRgb(48,38,56),12), Ice=Paint(145,216,255),
            Mark=Paint(58,154,255,126), Soft=Paint(255,255,255,34);
        static readonly Pen Hair=Line(Paint(220,238,255,114),2), White=Line(Brushes.White,2.3), IconPen=Line(Brushes.White,1.5),
            Outline=Line(Dark,2.7), Highlight=Line(Ice,3);
        static readonly Geometry Pointer=Geometry.Parse("M0,0 V32 L8,24 L15,39 L21,36 L14,21 L26,21 Z"),
            Enter=Geometry.Parse("M21 5 V14 H3 M9 8 L3 14 L9 20");
        static Brush Paint(byte r,byte g,byte b,byte a=255){
            var brush=new SolidColorBrush(Color.FromArgb(a,r,g,b));brush.Freeze();return brush;
        }
        static Pen Line(Brush brush,double width){
            var stroke=new Pen(brush,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            stroke.Freeze();return stroke;
        }

        internal GuideMotion(Canvas canvas,ImageSource image,bool effects,Motion app,ScaleTransform progress){
            this.progress=progress;
            this.effects=effects;
            lightLevel=app.color ? .86*app.intensity : 0;
            photo=(BitmapSource)image;
            crop=new ImageBrush(photo){Viewbox=new Rect(Peak.X/1120,Peak.Y/630,Peak.Width/1120,Peak.Height/630)};
            crop.Freeze();
            wide=new ImageBrush(photo){Viewbox=new Rect(Wide.X/1120,Wide.Y/630,Wide.Width/1120,Wide.Height/630)};
            wide.Freeze();
            spectrum=((Brush)app.host.FindResource("Spectrum")).CloneCurrentValue();
            spectrum.Freeze();
            bar=new GuideToolbar(app);
            tools=bar.Tools;
            Width=1120;Height=630;IsHitTestVisible=false;
            AddVisualChild(drawing);
            canvas.Children.Add(shade);canvas.Children.Add(area);canvas.Children.Add(this);canvas.Children.Add(light);
            canvas.Unloaded+=delegate{Stop();};
            canvas.IsVisibleChanged+=delegate{
                if(!canvas.IsVisible && watch.IsRunning){Finish();Still();}
            };
        }
        protected override int VisualChildrenCount{get{return 1;}}
        protected override Visual GetVisualChild(int index){return drawing;}

        int scene;
        bool released;
        internal void Play(int index){
            Stop();
            scene=index;
            if(scene==1 && poses==null){
                var sheet=GuideImage(Shots.LightTheme?"GuideLight.png":"GuideDark.png");
                poses=new BitmapSource[3];
                for(int i=0;i<poses.Length;i++){
                    poses[i]=new CroppedBitmap(sheet,new Int32Rect(0,i*540,960,540));
                    poses[i].Freeze();
                }
            }
            Visibility=Visibility.Visible;
            if(!effects || !SystemParameters.ClientAreaAnimation){Still();return;}
            watch.Restart();
            if(lightLevel>0)light.Play(lightLevel);
            CompositionTarget.Rendering+=Tick;
            Frame(0);
        }
        void Still(){
            // Prefer the useful step over the empty desktop after copy / stop.
            Frame(scene==2?2540:scene==6?5900:Ends[scene]);
            progress.ScaleX=1;
        }
        void Finish(){
            if(watch.IsRunning)CompositionTarget.Rendering-=Tick;
            watch.Reset();light.Stop();area.Clear();released=false;
        }
        internal void Stop(){
            Finish();
            progress.ScaleX=0;area.Opacity=1;shade.Opacity=0;
            Visibility=Visibility.Hidden;
        }
        void Tick(object sender,EventArgs args){
            double t=watch.Elapsed.TotalMilliseconds;
            if(!SystemParameters.ClientAreaAnimation){Finish();Still();return;}
            if(t>=Ends[scene]){Finish();t=Ends[scene];}
            Frame(t);
        }

        static double Mix(double a,double b,double u){return a+(b-a)*u;}
        static Point Travel(Point a,Point b,double u,double arc){
            double v=u*(1+.54*(1-u));
            return new Point(Mix(a.X,b.X,v),Mix(a.Y,b.Y,v)-4*v*(1-v)*arc);
        }
        FormattedText Caption(string value,int size){
            FormattedText text;
            if(!captions.TryGetValue(value,out text)){
                text=new FormattedText(value,CultureInfo.CurrentUICulture,System.Windows.FlowDirection.LeftToRight,Font,size,Brushes.White,1);
                captions.Add(value,text);
            }
            return text;
        }
        void Label(DrawingContext dc,string value,double x,double y,int size=28){
            var text=Caption(value,size);
            dc.DrawText(text,new Point(x-text.Width*.5,y-text.Height*.5));
        }
        static void Panel(DrawingContext dc,Rect r,double radius){
            dc.DrawRoundedRectangle(Glass,Hair,r,radius,radius);
        }
        static void Symbol(DrawingContext dc,Geometry icon,double x,double y,double scale=1.5,Pen pen=null){
            dc.PushTransform(new MatrixTransform(scale,0,0,scale,x-12*scale,y-12*scale));
            dc.DrawGeometry(null,pen??IconPen,icon);dc.Pop();
        }
        void CursorAt(DrawingContext dc,Point at,double press,bool right=false,bool shift=false){
            double k=.91-.07*press;
            dc.PushTransform(new MatrixTransform(k,0,0,k,at.X,at.Y));
            dc.DrawGeometry(Brushes.White,Outline,Pointer);
            if(press>0 && (right || shift)){
                dc.PushOpacity(press);
                double y=at.Y>530?-56:30;
                Panel(dc,new Rect(29,y,87,42),12);
                Label(dc,shift?"Shift":"ПКМ",72,y+20,22);
                dc.Pop();
            }
            dc.Pop();
        }
        static double Hold(double t,double down,double up){
            return Blend(t,down-60,down)*(1-Blend(t,up,up+72));
        }
        void Frame(double t){
            progress.ScaleX=Math.Min(1,t/Ends[scene]);
            bool words=scene==2,translate=scene==5,search=scene==4;
            double dismiss=words?Blend(t,2720,2840):search?Blend(t,1830,2000):
                translate?Blend(t,885,1050):Blend(t,1950,2080);
            double drag=words?Blend(t,965,1080)*(1-Blend(t,1840,1940)):
                search || translate?0:Blend(t,1010,1140);
            shade.Opacity=Blend(t,0,230)*.22*(1-dismiss);
            using(var dc=drawing.RenderOpen()){
                bar.Draw(dc,t,scene==6?1:translate&&t>=860?5:0,Math.Max(.68*drag,dismiss),search?t-520:-1);
                if(words)Words(dc,t);
                else if(search)Search(dc,t);
                else if(translate)Translate(dc,t);
                else Region(dc,t);
            }
        }
        void Region(DrawingContext dc,double t){
            bool lens=scene==3,editor=scene==1;
            var target=editor?Wide:Peak;
            Point a=target.TopLeft,b=target.BottomRight;
            double p=Blend(t,1000,1870);
            Point cursor=t<1000?Travel(Rest,a,Blend(t,150,835),36):Travel(a,b,p,4);
            if(p>0 && !released){
                area.Show(photo,Screen,new Rect(a,cursor),lens,lens?spectrum:null,false,p<1,a);
                released=p==1;
            }
            if(t>=1950){
                area.Opacity=1-Blend(t,1950,lens?2125:2010);
                if(editor){Edit(dc,t);return;}
                if(scene==6){Record(dc,t);return;}
                if(lens)Lens(dc,Blend(t,1950,2340));
                else Thumbnail(dc,Blend(t,1960,2180));
                cursor=Travel(b,lens?new Point(770,342):new Point(599,399),Blend(t,2110,2670),-14);
            }
            CursorAt(dc,cursor,Hold(t,950,1950),lens,editor);
        }
        void Thumbnail(DrawingContext dc,double u){
            var r=new Rect(807+12*(1-u),422+6*(1-u),286,181);
            dc.PushOpacity(u);
            dc.DrawRoundedRectangle(crop,White,r,17,17);
            dc.Pop();
        }
        void Edit(DrawingContext dc,double t){
            var from=new Point(624,227);var to=new Point(375,152);
            var at=new Point(644,204);
            var tip=Travel(from,to,Blend(t,3270,3800),-3);
            dc.PushOpacity(Blend(t,1950,2090));
            dc.DrawImage(poses[t<2640?0:t<4460?1:2],Screen);
            // GuideArt measures the real editor at 960 × 540, shown here at 1120 × 630.
            dc.DrawRectangle(wide,null,new Rect(146.15,73.5,893.03,491.17));
            if(t>=3270){
                var arrow=Editor.Arrow(from,tip,5.83,Carmine);
                if(arrow!=null)dc.DrawDrawing(arrow);
            }
            if(t>=5090){
                const string text="Встречаем рассвет";
                int count=0;
                while(count<text.Length && t>=Letters[count])count++;
                string value=text.Substring(0,count);
                if(t<6280)value+="│";
                var line=Caption(value,24);
                double width=Math.Max(76,line.WidthIncludingTrailingWhitespace+22);
                dc.DrawRoundedRectangle(Carmine,null,new Rect(at.X,at.Y,width,40),8,8);
                dc.DrawText(line,new Point(at.X+11,at.Y+3));
            }
            dc.Pop();
            var cursor=Travel(Wide.BottomRight,new Point(33,141),Blend(t,2090,2560),28);
            cursor=Travel(cursor,from,Blend(t,2730,3190),-19);
            if(t>=3270)cursor=Travel(tip,new Point(33,239),Blend(t,3960,4380),-10);
            cursor=Travel(cursor,at,Blend(t,4550,5000),12);
            cursor=Travel(cursor,new Point(722,391),Blend(t,5170,5490),6);
            CursorAt(dc,cursor,Hold(t,2620,2700)+Hold(t,3250,3820)+Hold(t,4440,4520)+Hold(t,5070,5140));
        }
        static readonly int[] Letters={5190,5250,5310,5360,5420,5470,5540,5590,5650,5730,5820,5870,5910,5970,6030,6090,6160};
        void Result(DrawingContext dc,double x,double y,bool lens){
            Panel(dc,new Rect(x,y,500,522),26);
            Symbol(dc,tools[lens?2:6],x+42,y+39,1.28);
            Label(dc,lens?"Google Объектив":"Поиск",x+(lens?193:112),y+37,27);
            Symbol(dc,tools[8],x+461,y+39,1.22);
            dc.DrawLine(Hair,new Point(x,y+76),new Point(x+500,y+76));
            Label(dc,lens?"Пример результата":"фьорды   ·   пример",x+250,y+108,23);
            dc.DrawRoundedRectangle(crop,null,new Rect(x+24,y+144,452,285),13,13);
            Label(dc,lens?"Горная вершина":"Фьорд",x+250,y+470,32);
        }
        void Lens(DrawingContext dc,double u){
            dc.PushOpacity(u);
            double x=588+42*(1-u);
            dc.PushClip(new RectangleGeometry(new Rect(x,54,500,288+234*u),26,26));
            Result(dc,x,54,true);
            dc.Pop();dc.Pop();
        }
        void Record(DrawingContext dc,double t){
            double done=Blend(t,6360,6490);
            dc.PushOpacity(Blend(t,1950,2095)*(1-done));
            Panel(dc,new Rect(384,405,352,72),36);
            dc.DrawEllipse(Brushes.OrangeRed,null,new Point(415,441),7.5,7.5);
            Label(dc,t<2950?"Через 3":t<3950?"Через 2":t<4950?"Через 1":t<5950?"00:00":"00:01",493,440,25);
            Label(dc,"456 × 288",619,440,22);
            if(t<4950)Symbol(dc,tools[8],701,441,1.12);
            else dc.DrawRoundedRectangle(Brushes.White,null,new Rect(691,431,20,20),4,4);
            dc.Pop();
            Point cursor=Travel(Peak.BottomRight,new Point(745,304),Blend(t,2170,2860),-10);
            cursor=Travel(cursor,new Point(702,441),Blend(t,5530,6180),-9);
            cursor=Travel(cursor,new Point(764,466),Blend(t,6480,6900),-4);
            CursorAt(dc,cursor,Hold(t,6270,6360));
            if(done>0){
                dc.PushOpacity(done);
                Panel(dc,new Rect(735,538,359,68),21);
                Symbol(dc,tools[1],780,572,1.23);
                Label(dc,"Видео сохранено",937,570,27);
                dc.Pop();
            }
        }
        internal static Rect WordBox(double start,double end){
            // Character boundaries in the fixed “Northern lights” caption.
            double left=WordEdge(Math.Min(start,end)),right=WordEdge(Math.Max(start,end));
            return new Rect(left,445,Math.Max(2,right-left),54);
        }
        static readonly double[] boundaries={129,161,187,205,221,247,272,289,316,328,339,350,376,403,419,445};
        static double WordEdge(double x){
            for(int i=1;i<boundaries.Length;i++)
                if(x<(boundaries[i-1]+boundaries[i])*.5)return boundaries[i-1];
            return boundaries[boundaries.Length-1];
        }
        void Words(DrawingContext dc,double t){
            Point a=new Point(135,472),b=new Point(445,472);
            double drag=Blend(t,960,1840),show=Blend(t,1840,1980),done=Blend(t,2720,2840);
            Point cursor=t<960?Travel(Rest,a,Blend(t,220,830),25):Travel(a,b,drag,0);
            if(drag>0 && done<1){
                dc.PushOpacity(1-done);
                var box=WordBox(a.X,cursor.X);
                dc.DrawRectangle(Mark,null,box);
                dc.DrawLine(Highlight,box.TopRight,box.BottomRight);
                dc.Pop();
            }
            if(show>0){
                cursor=Travel(b,new Point(155,385),Blend(t,2030,2490),-10);
                dc.PushOpacity(show*(1-done));
                dc.PushTransform(new TranslateTransform(0,5*(1-show)));
                Panel(dc,new Rect(45,346,544,75),24);
                if(t>=2470)dc.DrawRoundedRectangle(Soft,null,new Rect(56,355,189,57),16,16);
                Label(dc,"Копировать",151,382);
                Label(dc,"Найти",317,382);
                Label(dc,"Перевести",491,382);
                dc.Pop();dc.Pop();
                cursor=Travel(cursor,new Point(304,432),Blend(t,2850,3240),4);
            }
            CursorAt(dc,cursor,t<2100?Hold(t,925,1840):Hold(t,2630,2720),t<2100);
        }
        void Search(DrawingContext dc,double t){
            double open=Blend(t,1840,2200),enter=Hold(t,1600,1790);
            if(enter>0){
                dc.PushOpacity(enter);
                Panel(dc,new Rect(491,142,138,61),16);
                Label(dc,"Enter",540,171,25);
                Symbol(dc,Enter,596,172,1.14);
                dc.Pop();
            }
            if(open==0)return;
            dc.PushOpacity(open);
            dc.PushClip(new RectangleGeometry(new Rect(310,54,500,78+444*open),26,26));
            Result(dc,310,54,false);
            dc.Pop();dc.Pop();
        }
        void Translate(DrawingContext dc,double t){
            var button=GuideToolbar.Button(5);
            Point cursor=Travel(Rest,button,Blend(t,205,753),-15);
            double done=Blend(t,1370,1540);
            if(done>0){
                dc.PushOpacity(done);
                dc.DrawRoundedRectangle(Dark,null,new Rect(119,442,424,62),8,8);
                Label(dc,"Северное сияние",331,470,42);
                dc.Pop();
            }
            if(t>=930){
                dc.PushOpacity(Blend(t,930,1080));
                Panel(dc,new Rect(196,530,728,74),25);
                dc.DrawRoundedRectangle(Soft,null,new Rect(363,539,153,56),16,16);
                Label(dc,"Оригинал",282,565,25);Label(dc,"Перевод",439,565,25);
                Label(dc,done>0?"Русский":"Перевожу…",607,565,24);Label(dc,"Весь текст",788,565,24);
                Symbol(dc,tools[8],885,567,1.08);
                dc.Pop();
            }
            cursor=Travel(cursor,new Point(608,424),Blend(t,1030,1670),-23);
            CursorAt(dc,cursor,Hold(t,848,944));
        }
    }
}

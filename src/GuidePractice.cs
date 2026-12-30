using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenPick;

internal sealed partial class GuideLesson {
    BitmapSource pendingShot;
    string pendingText;
    Border selection;
    Point origin;
    MouseButton button;
    ModifierKeys held;

    void Frame(Button action=null){
        var path=new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M130,96 V84 Q130,72 142,72 H154 M377,72 H389 Q401,72 401,84 V96 M401,237 V249 Q401,261 389,261 H377 M154,261 H142 Q130,261 130,249 V237"),
            Stroke=Brushes.White,StrokeThickness=2.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            IsHitTestVisible=false};
        overlay.Children.Add(path);
        if(action!=null)Float(path.Data.Bounds,path.Data.Bounds.Bottom+17,action);
    }
    void Mark(Rect r){
        // Full-screen examples cover the practice area, leaving the lesson UI outside the frame.
        if(r==VideoFrame || r==new Rect(scene.RenderSize)){
            r=new Rect(Limit(new Point()),Limit(new Point(scene.ActualWidth,scene.ActualHeight)));
            r.Inflate(-1,-1);
        }
        if(selection==null || selection.Parent!=overlay){
            selection=new Border{BorderBrush=Brushes.White,BorderThickness=new Thickness(1),
                Child=new Border{BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromArgb(146,11,22,38))},
                Background=new SolidColorBrush(Color.FromArgb(16,145,213,255)),IsHitTestVisible=false};
            overlay.Children.Add(selection);
        }
        Canvas.SetLeft(selection,r.X);Canvas.SetTop(selection,r.Y);
        selection.Width=r.Width;selection.Height=r.Height;
    }
    BitmapSource Crop(Rect r){
        var image=new CroppedBitmap(photo,new Int32Rect((int)r.X,(int)r.Y,(int)r.Width,(int)r.Height));
        image.Freeze();
        return image;
    }
    void Snapshot(Rect r,bool edit){
        var pixels=Crop(r);
        Begin(edit?"edit":"shot");
        Mark(r);
        if(edit)Practice(pixels);else Result(pixels,false);
    }
    void Practice(BitmapSource pixels){
        bool copied=false;
        Editor.Practice(view,pixels,edited=>{copied=true;Result(edited,true);});
        if(!copied){
            if(panel.Children.Count==0)Open("edit");
            Toast(Ui.T("Редактор закрыт. Предыдущий снимок не изменился."));
        }
    }
    void Result(BitmapSource pixels,bool edit){
        Begin(edit?"edit":"shot",false);
        pendingShot=pixels;
        Say(edit?Ui.T("Снимок из редактора"):Ui.T("Снимок готов"),edit?
            Ui.T("Результат на миниатюре. Можете вставить его в сообщение или перейти к работе с текстом."):
            Ui.T("Перетащите миниатюру в сообщение или нажмите Ctrl + V."));
        var paste=Act(Ui.T("Вставить в сообщение"),Tabler.Copy,Paste);
        paste.Height=edit?48:78;paste.Width=330;
        paste.BorderThickness=new Thickness(1);paste.BorderBrush=Paint("Rule");
        var prompt=(TextBlock)((Panel)paste.Content).Children[1];
        Actions(paste);
        if(edit)Actions(NextStep());
        else Hint(Ui.T("Щёлкните по миниатюре, чтобы открыть редактор."));
        double scale=Math.Min(178d/pixels.PixelWidth,116d/pixels.PixelHeight);
        var preview=new Border{Width=pixels.PixelWidth*scale,Height=pixels.PixelHeight*scale,MinWidth=44,MinHeight=44,
            CornerRadius=new CornerRadius(9),Background=new ImageBrush(pixels){Stretch=Stretch.Uniform}};
        var thumbnail=new Button{Content=preview,
            Padding=new Thickness(0),Height=double.NaN,Background=surface,ToolTip=Ui.T("Открыть редактор"),
            BorderThickness=new Thickness(2),BorderBrush=Brushes.White};
        System.Windows.Automation.AutomationProperties.SetName(thumbnail,Ui.T("Редактировать снимок"));
        thumbnail.Click+=delegate{Practice(pixels);};
        overlay.Children.Add(thumbnail);
        thumbnail.Measure(new Size(182,120));
        Canvas.SetLeft(thumbnail,536-thumbnail.DesiredSize.Width);
        Canvas.SetTop(thumbnail,398-thumbnail.DesiredSize.Height);
        // Keep the entire drag inside the sample. Never offer a file to other applications.
        var offset=new TranslateTransform();
        thumbnail.RenderTransform=offset;
        var anchor=new Point();
        bool moving=false,over=false;
        Action<bool> highlight=inside=>{
            if(inside==over)return;
            over=inside;
            prompt.Text=inside?Ui.T("Отпустите здесь"):Ui.T("Вставить в сообщение");
            paste.BorderThickness=new Thickness(inside?2:1);
            paste.BorderBrush=inside?accent:Paint("Rule");
        };
        thumbnail.PreviewMouseLeftButtonDown+=(s,e)=>{
            anchor=e.GetPosition(scene);
            e.Handled=thumbnail.CaptureMouse();
        };
        thumbnail.PreviewMouseMove+=(s,e)=>{
            if(!thumbnail.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed)return;
            var delta=e.GetPosition(scene)-anchor;
            if(!moving && delta.Length<SystemParameters.MinimumHorizontalDragDistance)return;
            if(!moving){
                moving=true;
                Panel.SetZIndex(scene,1);
                thumbnail.Opacity=.6;
            }
            offset.X=delta.X;offset.Y=delta.Y;
            highlight(Inside(paste,e.GetPosition(paste)));
        };
        thumbnail.LostMouseCapture+=delegate{
            moving=false;
            Panel.SetZIndex(scene,0);
            offset.X=offset.Y=0;
            thumbnail.Opacity=1;
            highlight(false);
        };
        thumbnail.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!thumbnail.IsMouseCaptured)return;
            e.Handled=true;
            bool click=!moving && Inside(thumbnail,e.GetPosition(thumbnail));
            bool drop=Inside(paste,e.GetPosition(paste));
            thumbnail.ReleaseMouseCapture();
            if(click)Practice(pixels);
            else if(drop)Paste();
            else Toast(Ui.T("Отпустите миниатюру над кнопкой «Вставить в сообщение»."));
        };
    }
    static bool Inside(FrameworkElement element,Point p){return new Rect(element.RenderSize).Contains(p);}
    void CopyText(string text){
        Begin(tab,false);
        pendingText=text;
        Say(Ui.T("Текст скопирован"),Ui.T("Нажмите Ctrl + V, чтобы вставить его в учебное сообщение."));
        Actions(Act(Ui.T("Вставить"),Tabler.Copy,Paste,true));
    }
    void Paste(){
        if(pendingShot==null && pendingText==null)return;
        var pixels=pendingShot;
        var words=pendingText;
        Begin(tab,false);
        Say(Ui.T("Учебное сообщение"),"");
        FrameworkElement body=pixels==null?(FrameworkElement)Label(words,19,ink):new Image{Source=pixels,MaxWidth=315,MaxHeight=170};
        body.Margin=new Thickness(0);
        panel.Children.Add(new Border{Child=body,Background=surface,Padding=new Thickness(15),CornerRadius=new CornerRadius(14),
            HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,0,10)});
        var next=tab=="shot"?NextStep(()=>Practice(pixels)):NextStep();
        Actions(next);
        Hint(tab=="shot"?Ui.T("Теперь добавьте стрелку на этот же снимок."):Ui.T("Так можно вставить результат в чат или документ."));
        Toast(Ui.T("Учебное сообщение никуда не отправляется."),true);
        back=delegate{if(pixels!=null)Result(pixels,tab=="edit");else CopyText(words);};
    }
    void Keys(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){
            e.Handled=true;
            if(e.IsRepeat)return;
            if(options.IsVisible)Resume();
            else if(VideoBusy)EndVideo();
            else if(scene.IsMouseCaptured || overlay.IsMouseCaptureWithin)Open(tab);
            else if(back!=null)back();
            else if(lens || query.Text!="" || pendingShot!=null || pendingText!=null || lessonText!=null && tab=="text")Open(tab);
            else view.Close();
        }else if(options.IsVisible)return;
        else if(nav.IsKeyboardFocusWithin && (e.Key==Key.Left || e.Key==Key.Right)){
            int index=(Array.IndexOf(tabs,tab)+tabs.Length+(e.Key==Key.Left?-1:1))%tabs.Length;
            Open(tabs[index]);
            ((Button)((Grid)nav.Children[index]).Children[0]).Focus();
            e.Handled=true;
        }
        else if(query.IsKeyboardFocused && e.Key==Key.Enter){
            e.Handled=true;
            if(!e.IsRepeat)Search(query.Text);
        }else if(Keyboard.Modifiers==ModifierKeys.Control && !query.IsKeyboardFocused){
            if(e.Key==Key.A && tab=="text")SelectAllWords();
            else if(e.Key==Key.C && lessonText!=null)CopyText(lessonText);
            else if(e.Key==Key.V && (pendingShot!=null || pendingText!=null))Paste();
            else return;
            e.Handled=true;
        }
    }
    Point Limit(Point p){
        return new Point(Math.Max(0,Math.Min(overlay.Width,p.X)),Math.Max(53,Math.Min(scene.ActualHeight,p.Y)));
    }
    bool WordsGesture(Point from,MouseButton mouse,ModifierKeys mods){
        return !lens && !mods.HasFlag(ModifierKeys.Alt) &&
            (tab=="text" || tab=="translate" || mouse==MouseButton.Right && OnWords(from));
    }
    void InitPointer(){
        scene.MouseDown+=(s,e)=>{
            if(options.IsVisible || VideoBusy || overlay.Background==null || scene.IsMouseCaptured || e.OriginalSource!=overlay ||
                e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Right)return;
            var at=e.GetPosition(scene);
            if(at!=Limit(at) || !scene.CaptureMouse())return;
            e.Handled=true;
            origin=at;button=e.ChangedButton;held=Keyboard.Modifiers;
            overlay.Children.Clear();
            if(tab!="video" && WordsGesture(origin,button,held))TextDrag(origin,at);
            else Mark(new Rect(origin,at));
        };
        scene.MouseMove+=(s,e)=>{
            if(!scene.IsMouseCaptured)return;
            var p=Limit(e.GetPosition(scene));
            if(tab!="video" && WordsGesture(origin,button,held))TextDrag(origin,p);
            else Mark(new Rect(origin,p));
        };
        scene.MouseUp+=(s,e)=>{
            if(!scene.IsMouseCaptured || e.ChangedButton!=button)return;
            var end=Limit(e.GetPosition(scene));
            scene.ReleaseMouseCapture();
            e.Handled=true;
            Finish(origin,end,button,held|Keyboard.Modifiers);
        };
    }
    void Finish(Point from,Point to,MouseButton mouse,ModifierKeys mods){
        var r=new Rect(from,to);
        if(tab=="video"){
            overlay.Children.Clear();
            VideoRegion(r);
            return;
        }
        bool right=mouse==MouseButton.Right;
        bool words=tab=="text" || tab=="translate";
        if(WordsGesture(from,mouse,mods) && PickWords(from,to,words))return;
        if(right || lens || words && mods.HasFlag(ModifierKeys.Alt)){
            if(r.Width<6 || r.Height<6)r=peak.Contains(from)?peak:
                new Rect(Math.Max(0,Math.Min(overlay.Width-300,from.X-150)),Math.Max(53,Math.Min(scene.ActualHeight-208,from.Y-104)),300,208);
            if(confirm || mods.HasFlag(ModifierKeys.Control))Review(r);
            else Lens(r);
        }else if(r.Width<9 || r.Height<9){
            Open(tab);
            Toast(tab=="search"?Ui.T("Для поиска щёлкните правой кнопкой по горе."):Ui.T("Удерживайте кнопку мыши и обведите фрагмент."));
        }else if(tab=="edit" && !mods.HasFlag(ModifierKeys.Shift)){
            Begin("edit");Mark(r);
            Say(Ui.T("Область выделена"),Ui.T("Чтобы сразу открыть редактор, удерживайте Shift при выделении."));
            Actions(Act(Ui.T("Открыть редактор"),Tabler.Brush,()=>Snapshot(r,true),true));
        }else Snapshot(r,mods.HasFlag(ModifierKeys.Shift));
    }
}

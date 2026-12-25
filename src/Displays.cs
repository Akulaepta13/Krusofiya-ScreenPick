using System;
using System.Linq;
using System.Windows;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

sealed partial class Motion {
    // Keep the bitmap in desktop pixels. WPF uses a single transform for the entire HWND.
    static Drawing.Rectangle[] Displays(Drawing.Rectangle desktop){
        var screens=Forms.Screen.AllScreens;
        if(screens.Length==1)return new[]{new Drawing.Rectangle(Drawing.Point.Empty,desktop.Size)};
        return screens.Select(s=>RelativeToDesktop(s.Bounds,desktop)).Distinct().ToArray();
    }
    static Drawing.Rectangle RelativeToDesktop(Drawing.Rectangle screen,Drawing.Rectangle desktop){
        screen.Offset(-desktop.Left,-desktop.Top);
        return screen;
    }
    static Rect ScreenRect(Drawing.Rectangle screen,double x=1,double y=1){
        return new Rect(screen.X*x,screen.Y*y,screen.Width*x,screen.Height*y);
    }
    Drawing.Rectangle[] displays;
    Drawing.Rectangle desktopBounds;
    Drawing.Point? earlyCursor;
    Rect panelArea,panelPixels;
    bool Multiple {get{return displays!=null && displays.Length>1;}}
    Rect PanelArea {get{return Multiple?panelArea:new Rect(0,0,host.Width,host.Height);}}
    Rect PanelPixels {get{return Multiple?panelPixels:new Rect(0,0,frozen.PixelWidth,frozen.PixelHeight);}}
    double PanelCenter {get{return PanelArea.Left+PanelArea.Width*.5;}}
    Thickness PanelMargin(double left=0,double top=0,double right=0){
        var p=PanelArea;
        return new Thickness(p.Left+left,p.Top+top,Math.Max(0,host.Width-p.Right)+right,Math.Max(0,host.Height-p.Bottom));
    }
    void LayoutDisplays(Drawing.Rectangle desktop,Drawing.Rectangle[] screens,Drawing.Point cursor){
        desktopBounds=desktop;
        displays=screens;
        var focus=Array.Find(screens,r=>r.Contains(cursor.X-desktop.X,cursor.Y-desktop.Y));
        if(focus.IsEmpty)focus=screens[0];
        panelPixels=ScreenRect(focus);
        double x=host.Width/desktop.Width,y=host.Height/desktop.Height;
        panelArea=ScreenRect(focus,x,y);
        edges.SetScreens(Multiple?screens.Select(r=>ScreenRect(r,x,y)).ToArray():null);
        FitLayout();
    }
    Rect DisplayAt(Point pixel){
        if(Multiple)foreach(var screen in displays)if(screen.Contains((int)pixel.X,(int)pixel.Y))return ScreenRect(screen);
        return PanelPixels;
    }
    Rect TipScreen(Point center){
        if(Multiple)foreach(var screen in displays){
            var rect=ScreenRect(screen,host.Width/desktopBounds.Width,host.Height/desktopBounds.Height);
            if(rect.Contains(center) && center.X<rect.Right && center.Y<rect.Bottom)return rect;
        }
        return PanelArea;
    }
    Rect? WordScreen(Point pixel){return Multiple?(Rect?)DisplayAt(pixel):null;}
    static Point SelectionTip(Rect box,Rect area,bool text){
        double y=text?(box.Top-area.Top<140?box.Bottom+72:box.Top-8)
                     :(box.Bottom+62<area.Bottom?box.Bottom+55:box.Top-9);
        return new Point(Math.Max(area.Left+1,Math.Min(box.Left+box.Width*.5,area.Right-1)),
                         Math.Max(area.Top+1,Math.Min(y,area.Bottom-1)));
    }
    Point SelectionTip(Rect box,bool text){
        return SelectionTip(box,TipScreen(new Point(box.Left+box.Width*.5,box.Top+box.Height*.5)),text);
    }
    System.Collections.Generic.List<OcrWord> PanelWords(){
        return Multiple?words.Where(w=>panelPixels.Contains(w.Bounds)).ToList():words;
    }
}

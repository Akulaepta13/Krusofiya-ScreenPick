using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ScreenPick;
using ShapePath=System.Windows.Shapes.Path;

namespace ScreenPick {
    // Automatic focus (e.g. opening settings) is not keyboard navigation.
    internal static class KeyboardCue {
        internal static void Track(FrameworkElement root){
            root.Resources["KeyboardCue"]=Visibility.Hidden;
            root.PreviewKeyDown+=(s,e)=>{
                var key=e.Key;
                if(key==Key.Tab || key==Key.Apps || key==Key.F10 ||
                   (key>=Key.PageUp && key<=Key.Down && !(e.OriginalSource is System.Windows.Controls.TextBox)))
                    Show(root,true);
            };
            root.PreviewMouseDown+=delegate{Show(root,false);};
            root.IsVisibleChanged+=delegate{if(!root.IsVisible)Show(root,false);};
        }

        internal static void Show(FrameworkElement root,bool show){
            var state=show?Visibility.Visible:Visibility.Hidden;
            if((Visibility)root.Resources["KeyboardCue"]!=state)root.Resources["KeyboardCue"]=state;
        }
    }

    // Share the action and active tool fills across all windows.
    internal static class WavePalette {
        internal static string[] GlassColors(bool light){
            return light?new[]{"#FFC6E9FB","#FCEFF3FA","#FAFFD6C4"}:new[]{"#FA1B3047","#FA1B2337","#FA302638"};
        }
        internal static void Apply(Window window,bool light,bool high){
            window.Resources["ActiveMode"]=high?(Brush)SystemColors.HighlightBrush:light
                ?Wash(Color.FromRgb(119,227,242),Color.FromRgb(116,185,250))
                :Wash(Color.FromRgb(133,237,246),Color.FromRgb(145,198,255));
            window.Resources["WaveAction"]=high?(Brush)SystemColors.HighlightBrush:
                light?Wash(Color.FromRgb(17,89,117),Color.FromRgb(39,95,169)):(Brush)window.Resources["ActiveMode"];
            window.Resources["WaveActionInk"]=high?SystemColors.HighlightTextBrush:light?Brushes.White:Brushes.Black;
        }

        static LinearGradientBrush Wash(Color start,Color end){
            var brush=new LinearGradientBrush(start,end,new Point(0,0),new Point(1,.65));
            brush.Freeze();
            return brush;
        }
    }
}

sealed partial class Motion {
    const int DockPaddingY=6,DockHeight=41+2*DockPaddingY,DockRadius=18;
    static void ShapeDock(Window host){
        Palette(host,false,false);
        var dock=(FrameworkElement)host.FindName("dock");
        var frame=(FrameworkElement)host.FindName("frame");
        var modes=(FrameworkElement)host.FindName("modes");
        var field=(FrameworkElement)host.FindName("field");
        var plate=(ShapePath)host.FindName("plate");
        var rim=(ShapePath)host.FindName("fieldRim");
        host.Resources["ModeShape"]=SmoothBorder.Shape(new Rect(0,0,40,37),DockRadius-DockPaddingY-2);
        // Keep the corner radius when compact mode narrows the buttons.
        frame.SizeChanged+=delegate{
            if(frame.ActualWidth>1 && frame.ActualWidth<41)
                modes.Resources["ModeShape"]=SmoothBorder.Shape(new Rect(0,0,frame.ActualWidth-1,37),DockRadius-DockPaddingY-1.5);
            else modes.Resources.Remove("ModeShape");
        };
        dock.SizeChanged+=delegate{
            if(dock.ActualWidth>1 && dock.ActualHeight>1)
                plate.Data=SmoothBorder.Shape(new Rect(.5,.5,dock.ActualWidth-1,dock.ActualHeight-1),DockRadius);
        };
        field.SizeChanged+=delegate{
            field.Clip=rim.Data=SmoothBorder.Shape(new Rect(field.RenderSize),DockRadius-DockPaddingY);
        };
    }
    static LinearGradientBrush Palette(Window host,bool light,bool high){
        string[] keys={"InkColor","Soft","Separator","Panel","Highlight","Selected","Inverse","SearchFocus","Rim","ActiveInk"};
        string[] palette=light
            ?new[]{"#191B20","#494D56","#39203252","#F7FAFF","#1C1C5678","#155A78","White","#155A78","#36162136","Black"}
            :new[]{"#F5F6F8","#BABEC5","#45C3D0EF","#181F32","#269AE9F4","#185673","White","#9AE9F4","#3EBAD8F3","Black"};
        var converter=new BrushConverter();
        var system=new[]{SystemColors.WindowTextBrush,SystemColors.WindowTextBrush,SystemColors.WindowTextBrush,SystemColors.WindowBrush,
            SystemColors.ControlBrush,SystemColors.HighlightBrush,SystemColors.HighlightTextBrush,SystemColors.WindowTextBrush,SystemColors.WindowTextBrush,
            SystemColors.HighlightTextBrush};
        for(int i=0;i<keys.Length;i++)host.Resources[keys[i]]=high?system[i]:converter.ConvertFromString(palette[i]);
        WavePalette.Apply(host,light,high);
        var glass=((LinearGradientBrush)host.FindResource("Glass")).Clone();
        var colors=WavePalette.GlassColors(light);
        for(int i=0;i<3;i++)glass.GradientStops[i].Color=high?SystemColors.WindowColor:(Color)ColorConverter.ConvertFromString(colors[i]);
        host.Resources["Glass"]=glass;
        return glass;
    }
}

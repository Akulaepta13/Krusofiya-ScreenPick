using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Path=System.Windows.Shapes.Path;

namespace ScreenPick {
    // Loose XAML is shared by ScreenPick, the first-frame baker and test executables.
    internal static class WindowMarkup {
        internal static object Parse(string markup){
            return XamlReader.Parse(Ui.Markup(markup).Replace("@assembly",typeof(WindowMarkup).Assembly.GetName().Name));
        }
        internal static Window Load(Stream source){
            using(var reader=new StreamReader(source))
                return (Window)Parse(reader.ReadToEnd());
        }
    }

    // Tabler Icons 3.62.0 by Paweł Kuna, MIT (docs/Tabler-LICENSE.txt).
    // https://github.com/tabler/tabler-icons - frozen paths on the original 24-unit grid.
    public static class Tabler {
        static Geometry Draw(string path){
            var data=Geometry.Parse(path);
            data.Freeze();
            return data;
        }

        // Keep the drawing grid and the label position fixed. Dense pictograms
        // need slightly more breathing room than open outlines in the same slot.
        internal static Path Symbol(Geometry data,double size){
            bool grid=size==24;
            double weight=grid?1.75:size>=16?1.5:1.25;
            var path=new Path{Data=data,Width=size,Height=size,Stretch=grid?Stretch.None:Stretch.Uniform,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            if(grid){
                double side=data==Photo?21:
                    data==Keyboard || data==Circle || data==Copy?22:
                    data==ShieldCheck || data==Adjustments || data==Refresh?23:24;
                if(side<24)path.RenderTransform=new ScaleTransform(side/24,side/24,12,12);
                if(data==Keyboard || data==Photo || data==Brush || data==Blur || data==Language || data==Layers)weight=1.6;
                else if(data==Pin)weight=1.9;
            }
            path.StrokeThickness=SystemParameters.HighContrast?System.Math.Max(1.8,weight):weight;
            return path;
        }

        internal static Path ButtonSymbol(Geometry data,double size){
            var icon=Symbol(data,size);
            icon.IsHitTestVisible=false;
            icon.SetBinding(Path.StrokeProperty,new Binding("Foreground"){
                RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ButtonBase),1)});
            return icon;
        }

        public static readonly Geometry Keyboard=Draw("M2 8a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2zm4 2v.01m4-.01v.01m4-.01v.01m4-.01v.01M6 14v.01M18 14v.01M10 14l4 .01");
        public static readonly Geometry Photo=Draw("M15 8h.01M3 6a3 3 0 0 1 3-3h12a3 3 0 0 1 3 3v12a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3z M3 16l5-5c.928-.893 2.072-.893 3 0l5 5 M14 14l1-1c.928-.893 2.072-.893 3 0l3 3");
        public static readonly Geometry Video=Draw("M15 10l4.553-2.276A1 1 0 0 1 21 8.618v6.764a1 1 0 0 1-1.447.894L15 14zM3 8a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z");
        public static readonly Geometry Language=Draw("M9 6.371C9 10.789 6.761 13 4 13m0-6.629h7 M5 9c0 2.144 2.252 3.908 6 4m1 7l4-9l4 9m-.9-2h-6.2M6.694 3l.793.582");
        public static readonly Geometry Adjustments=Draw("M12 6a2 2 0 1 0 4 0a2 2 0 1 0-4 0M4 6h8m4 0h4M6 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0m-2 0h2m4 0h10m-5 6a2 2 0 1 0 4 0a2 2 0 1 0-4 0M4 18h11m4 0h1");
        public static readonly Geometry Refresh=Draw("M20 11A8.1 8.1 0 0 0 4.5 9M4 5v4h4m-4 4a8.1 8.1 0 0 0 15.5 2m.5 4v-4h-4");
        public static readonly Geometry Movie=Draw("M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zm4-2v16m8-16v16M4 8h4m-4 8h4m-4-4h16m-4-4h4m-4 8h4");
        public static readonly Geometry Play=Draw("M7 4v16l13-8z");
        public static readonly Geometry OpenNewWindow=Draw("M12 6H6a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-6m-7 1l9-9m-5 0h5v5");
        public static readonly Geometry Download=Draw("M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2M7 11l5 5l5-5m-5-7v12");
        public static readonly Geometry CheckCircle=Draw("M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0 M9 12l2 2l4-4");
        public static readonly Geometry WarningCircle=Draw("M3 12a9 9 0 1 0 18 0a9 9 0 0 0-18 0m9-4v4m0 4h.01");
        public static readonly Geometry ArrowUpRight=Draw("M17 7L7 17M8 7h9v9");
        public static readonly Geometry LogOut=Draw("M14 8V6a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h7a2 2 0 0 0 2-2v-2 M9 12h12l-3-3m0 6l3-3");
        public static readonly Geometry ChevronRight=Draw("M9 6l6 6l-6 6");
        public static readonly Geometry Search=Draw("M3 10a7 7 0 1 0 14 0a7 7 0 1 0-14 0m18 11l-6-6");
        public static readonly Geometry Settings=Draw("M10.325 4.317c.426-1.756 2.924-1.756 3.35 0a1.724 1.724 0 0 0 2.573 1.066c1.543-.94 3.31.826 2.37 2.37a1.724 1.724 0 0 0 1.065 2.572c1.756.426 1.756 2.924 0 3.35a1.724 1.724 0 0 0-1.066 2.573c.94 1.543-.826 3.31-2.37 2.37a1.724 1.724 0 0 0-2.572 1.065c-.426 1.756-2.924 1.756-3.35 0a1.724 1.724 0 0 0-2.573-1.066c-1.543.94-3.31-.826-2.37-2.37a1.724 1.724 0 0 0-1.065-2.572c-1.756-.426-1.756-2.924 0-3.35a1.724 1.724 0 0 0 1.066-2.573c-.94-1.543.826-3.31 2.37-2.37c1 .608 2.296.07 2.572-1.065 M9 12a3 3 0 1 0 6 0a3 3 0 0 0-6 0");
        public static readonly Geometry Close=Draw("M18 6L6 18M6 6l12 12");
        public static readonly Geometry Maximize=Draw("M4 8V6a2 2 0 0 1 2-2h2M4 16v2a2 2 0 0 0 2 2h2m8-16h2a2 2 0 0 1 2 2v2m-4 12h2a2 2 0 0 0 2-2v-2");
        public static readonly Geometry Plus=Draw("M12 5v14m-7-7h14");
        public static readonly Geometry Computer=Draw("M3 5a1 1 0 0 1 1-1h16a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1zm4 15h10m-8-4v4m6-4v4");
        public static readonly Geometry Text=Draw("M6 4h12m-6 0v16");
        public static readonly Geometry Volume=Draw("M15 8a5 5 0 0 1 0 8m2.7-11a9 9 0 0 1 0 14M6 15H4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1h2l3.5-4.5A.8.8 0 0 1 11 5v14a.8.8 0 0 1-1.5.5z");
        public static readonly Geometry Microphone=Draw("M9 5a3 3 0 0 1 3-3a3 3 0 0 1 3 3v5a3 3 0 0 1-3 3a3 3 0 0 1-3-3z M5 10a7 7 0 0 0 14 0M8 21h8m-4-4v4");
        public static readonly Geometry VolumeOff=Draw("M15 8a5 5 0 0 1 1.912 4.934m-1.377 2.602A5 5 0 0 1 15 16m2.7-11a9 9 0 0 1 2.362 11.086m-1.676 2.299A9 9 0 0 1 17.7 19M9.069 5.054L9.5 4.5A.8.8 0 0 1 11 5v2m0 4v8a.8.8 0 0 1-1.5.5L6 15H4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1h2l1.294-1.664M3 3l18 18");
        public static readonly Geometry MicrophoneOff=Draw("M3 3l18 18M9 5a3 3 0 0 1 6 0v5a3 3 0 0 1-.13.874m-2 2A3 3 0 0 1 9 10.002v-1 M5 10a7 7 0 0 0 10.846 5.85m2-2A6.97 6.97 0 0 0 18.998 10M8 21h8m-4-4v4");
        public static readonly Geometry ChevronLeft=Draw("M15 6l-6 6l6 6");
        public static readonly Geometry Check=Draw("M5 12l5 5L20 7");
        public static readonly Geometry ChevronUp=Draw("M6 15l6-6l6 6");
        public static readonly Geometry ChevronDown=Draw("M6 9l6 6l6-6");
        public static readonly Geometry Copy=Draw("M7 9.667A2.667 2.667 0 0 1 9.667 7h8.666A2.667 2.667 0 0 1 21 9.667v8.666A2.667 2.667 0 0 1 18.333 21H9.667A2.667 2.667 0 0 1 7 18.333z M4.012 16.737A2 2 0 0 1 3 15V5c0-1.1.9-2 2-2h10c.75 0 1.158.385 1.5 1");
        public static readonly Geometry Dots=Draw("M4 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0m7 0a1 1 0 1 0 2 0a1 1 0 1 0-2 0m7 0a1 1 0 1 0 2 0a1 1 0 1 0-2 0");
        public static readonly Geometry InfoCircle=Draw("M3 12a9 9 0 1 0 18 0a9 9 0 0 0-18 0m9-3h.01 M11 12h1v4h1");
        public static readonly Geometry Square=Draw("M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z");
        public static readonly Geometry Pin=Draw("M15 4.5l-4 4L7 10l-1.5 1.5l7 7L14 17l1.5-4l4-4M9 15l-4.5 4.5M14.5 4L20 9.5");
        public static readonly Geometry PinFilled=Draw("F1 M15.113 3.21l.094.083l5.5 5.5a1 1 0 0 1-1.175 1.59l-3.172 3.171l-1.424 3.797a1 1 0 0 1-.158.277l-.07.08l-1.5 1.5a1 1 0 0 1-1.32.082l-.095-.083L9 16.415l-3.793 3.792a1 1 0 0 1-1.497-1.32l.083-.094L7.585 15l-2.792-2.793a1 1 0 0 1-.083-1.32l.083-.094l1.5-1.5a1 1 0 0 1 .258-.187l.098-.042l3.796-1.425l3.171-3.17a1 1 0 0 1 1.497-1.26z");
        public static readonly Geometry Brush=Draw("M3 21v-4a4 4 0 1 1 4 4z M21 3A16 16 0 0 0 8.2 13.2M21 3a16 16 0 0 1-10.2 12.8 M10.6 9a9 9 0 0 1 4.4 4.4");
        public static readonly Geometry Circle=Draw("M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0");
        public static readonly Geometry Blur=Draw("M12 21a9 9 0 0 0 2.32-.302a9 9 0 0 0 1.74-16.733A9 9 0 1 0 12 21m0-18v17m0-8h9m-9-3h8m-8-3h6m-6 12h6m-6-3h8");
        public static readonly Geometry Eraser=Draw("M19 20H8.5l-4.21-4.3a1 1 0 0 1 0-1.41l10-10a1 1 0 0 1 1.41 0l5 5a1 1 0 0 1 0 1.41L11.5 20m6.5-6.7L11.7 7");
        public static readonly Geometry Crop=Draw("M8 5v10a1 1 0 0 0 1 1h10 M5 8h10a1 1 0 0 1 1 1v10");
        public static readonly Geometry Undo=Draw("M9 14l-4-4l4-4 M5 10h11a4 4 0 1 1 0 8h-1");
        public static readonly Geometry Redo=Draw("M15 14l4-4l-4-4 M19 10H8a4 4 0 1 0 0 8h1");
        public static readonly Geometry Layers=Draw("M12 4L4 8l8 4l8-4zm-8 8l8 4l8-4M4 16l8 4l8-4");
        public static readonly Geometry Star=Draw("M12 17.75l-6.172 3.245l1.179-6.873l-5-4.867l6.9-1l3.086-6.253l3.086 6.253l6.9 1l-5 4.867l1.179 6.873z");
        public static readonly Geometry Trash=Draw("M4 7h16m-10 4v6m4-6v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4a1 1 0 0 1 1-1h4a1 1 0 0 1 1 1v3");
        public static readonly Geometry Lock=Draw("M5 13a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2z M11 16a1 1 0 1 0 2 0a1 1 0 0 0-2 0m-3-5V7a4 4 0 1 1 8 0v4");
        public static readonly Geometry SidebarExpand=Draw("M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zm5-2v16 M14 10l2 2l-2 2");
        public static readonly Geometry SidebarCollapse=Draw("M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zm5-2v16 M15 10l-2 2l2 2");
        public static readonly Geometry Minus=Draw("M5 12h14");
        public static readonly Geometry TextSquare=Draw("M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2zm7 3h4m-2 0v8");
        public static readonly Geometry ArrowUp=Draw("M12 5v14m6-8l-6-6m-6 6l6-6");
        public static readonly Geometry ArrowDown=Draw("M12 5v14m6-6l-6 6m-6-6l6 6");
        public static readonly Geometry Triangle=Draw("M10.363 3.591L2.257 17.125a1.914 1.914 0 0 0 1.636 2.871h16.214a1.914 1.914 0 0 0 1.636-2.87L13.637 3.59a1.914 1.914 0 0 0-3.274 0");
        public static readonly Geometry Rhombus=Draw("M13.446 2.6l7.955 7.954a2.045 2.045 0 0 1 0 2.892l-7.955 7.955a2.045 2.045 0 0 1-2.892 0l-7.955-7.955a2.045 2.045 0 0 1 0-2.892l7.955-7.955a2.045 2.045 0 0 1 2.892 0");
        public static readonly Geometry ShieldCheck=Draw("M11.46 20.846A12 12 0 0 1 3.5 6A12 12 0 0 0 12 3a12 12 0 0 0 8.5 3a12 12 0 0 1-.09 7.06M15 19l2 2l4-4");
        public static readonly Geometry ArrowDownRight=Draw("M7 7l10 10m0-9v9H8");
        public static readonly Geometry ArrowDownLeft=Draw("M17 7L7 17m9 0H7V8");
        public static readonly Geometry ArrowUpLeft=Draw("M7 7l10 10M16 7H7v9");
        public static readonly Geometry Highlight=Draw("M3 19h4L17.5 8.5a2.828 2.828 0 1 0-4-4L3 15zm9.5-13.5l4 4m-12 4l4 4M21 15v4h-8l4-4z");
        public static readonly Geometry MagicWand=Draw("M6 21L21 6l-3-3L3 18zm9-15l3 3M9 3a2 2 0 0 0 2 2a2 2 0 0 0-2 2a2 2 0 0 0-2-2a2 2 0 0 0 2-2m10 10a2 2 0 0 0 2 2a2 2 0 0 0-2 2a2 2 0 0 0-2-2a2 2 0 0 0 2-2");
        public static readonly Geometry Line=Draw("M4 18a2 2 0 1 0 4 0a2 2 0 1 0-4 0M16 6a2 2 0 1 0 4 0a2 2 0 1 0-4 0M7.5 16.5l9-9");
        public static readonly Geometry Swap=Draw("M7 10h14l-4-4m0 8H3l4 4");
        public static readonly Geometry AreaSearch=Draw("M8 11a3 3 0 1 0 6 0a3 3 0 0 0-6 0m8 5l-2.5-2.5M3 7V5a2 2 0 0 1 2-2h2M3 17v2a2 2 0 0 0 2 2h2M17 3h2a2 2 0 0 1 2 2v2m-4 14h2a2 2 0 0 0 2-2v-2");
        public static readonly Geometry Rectangle=Draw("M3 7a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z");
        public static readonly Geometry Grip=Draw("M8 5a1 1 0 1 0 2 0a1 1 0 1 0-2 0m0 7a1 1 0 1 0 2 0a1 1 0 1 0-2 0m0 7a1 1 0 1 0 2 0a1 1 0 1 0-2 0m6-14a1 1 0 1 0 2 0a1 1 0 1 0-2 0m0 7a1 1 0 1 0 2 0a1 1 0 1 0-2 0m0 7a1 1 0 1 0 2 0a1 1 0 1 0-2 0");
        public static readonly Geometry Pencil=Draw("M4 20h4L18.5 9.5a2.828 2.828 0 1 0-4-4L4 16zm9.5-13.5l4 4");

        // Composite actions and handles specific to ScreenPick.
        public static readonly Geometry Capture=Draw("M3 7V5a2 2 0 0 1 2-2h2M3 17v2a2 2 0 0 0 2 2h2M17 3h2a2 2 0 0 1 2 2v2m-4 14h2a2 2 0 0 0 2-2v-2M12 8v8m-4 -4h8");
        public static readonly Geometry ScreenSearch=Draw("M12 16H4a1.5 1.5 0 0 1 -1.5 -1.5v-9A1.5 1.5 0 0 1 4 4h16a1.5 1.5 0 0 1 1.5 1.5V10M12 16v4m-3 0h6M14.55 15a3.2 3.2 0 1 0 6.4 0a3.2 3.2 0 1 0 -6.4 0M20 17.25L23 20.25");
        public static readonly Geometry Redact=Draw("M3 8a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z");
        public static readonly Geometry DoubleArrow=Draw("M5 19L19 5M5 12v7h7M12 5h7v7");
        public static readonly Geometry VariantCorner=Draw("M4 20h16V4");
    }
}

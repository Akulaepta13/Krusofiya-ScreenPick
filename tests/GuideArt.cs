using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Use the real controls for each tool. The lesson only draws the photo, pointer and marks.
internal sealed partial class Editor {
    [STAThread] static void Main(string[] args){
        foreach(bool light in new[]{false,true}){
            Shots.Theme=light?"light":"dark";
            var blank=new WriteableBitmap(880,484,96,96,PixelFormats.Pbgra32,null);
            var editor=new Editor(new[]{new Shots.Shot(blank)});
            editor.ApplyTheme(light,false);
            var root=(FrameworkElement)editor.window.Content;
            const int w=960,h=540;
            var sheet=new WriteableBitmap(w,h*3,96,96,PixelFormats.Pbgra32,null);
            var buffer=new byte[w*h*4];
            for(int i=0;i<3;i++){
                if(i==2){
                    editor.BeginStroke(new Point(469,156),()=>true,false);
                    editor.FinishStroke(new Point(220,81));
                    editor.picture.Visibility=Visibility.Hidden;
                }
                editor.Mode(i);
                root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
                editor.UpdateView();
                var frame=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                frame.Render(root);frame.CopyPixels(buffer,w*4,0);
                sheet.WritePixels(new Int32Rect(0,i*h,w,h),buffer,w*4,0);
                var b=editor.modes[i];
                var center=b.TranslatePoint(new Point(b.ActualWidth/2,b.ActualHeight/2),root);
                var p=editor.stage.TranslatePoint(new Point(),root);
                if(Math.Abs(center.X-36)>4 || Math.Abs(center.Y-(i==0?225.5:i==1?147.5:186.5))>4 ||
                   Math.Abs(p.X-133)>2 || Math.Abs(p.Y-61)>2 || Math.Abs(editor.picture.Scale-6.0/7)>.003)
                    throw new InvalidOperationException("Update the editor lesson coordinates for "+center+" / "+p);
            }
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(sheet));
            using(var file=File.Create(Path.Combine(args[0],light?"GuideLight.png":"GuideDark.png")))png.Save(file);
            editor.closing=true;
            editor.Close();
        }
    }
}

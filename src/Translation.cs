using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

sealed partial class Motion {
    List<OcrSelection.Block> translatedBlocks;
    string[] translatedLines;
    string translatedSource,translatedLanguage;
    double translationX,translationY;
    bool showOriginal;
    void ForgetTranslation(){
        ink.IsHitTestVisible=false;ink.RenderTransform=Transform.Identity;
        translatedBlocks=null;translatedLines=null;translatedSource=null;showOriginal=false;
    }
    string translationAddress;
    void CancelTranslation(){
        if(translationAddress==null)return;
        translationAddress=null;++serial;
        if(web!=null && web.Session!=null && !showing){
            web.Visibility=Visibility.Hidden;
            web.Session.Stop();ClearPage(serial);
        }
    }
    static readonly Dictionary<string,string> repositoryLabels=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"Pull requests","Запросы на слияние"},{"Go to","Перейти"},{"Fork","Форк"},{"Forks","Форки"},{"Go to file","К файлу"},
        {"Issues","Задачи"},{"Actions","Автоматизация"},{"Projects","Проекты"},{"Discussions","Обсуждения"},
        {"Security and quality","Безопасность и качество"},{"Insights","Статистика"},{"Settings","Настройки"},
        {"About","Описание"},{"Add file","Добавить файл"},{"Watch","Следить"},{"Unpin","Открепить"},
        {"Star","Звезда"},{"Stars","Звёзды"},{"Code","Код"},{"Public","Публичный"},{"Releases","Релизы"},
        {"Commits","Коммиты"},{"Tags","Теги"},{"Branches","Ветки"},{"Branch","Ветка"}
    };
    static bool RepositoryScreen(List<OcrSelection.Block> blocks){
        return blocks.Any(b=>Regex.IsMatch(b.Text,@"\b(?:pull requests|github\.com|go to file)\b",RegexOptions.IgnoreCase)) &&
            blocks.Any(b=>Regex.IsMatch(b.Text,@"\b(?:issues|actions|commits|fork|tags|insights)\b",RegexOptions.IgnoreCase));
    }
    static string LocalLabel(string text){
        string key=text.Trim(' ','>','•','·');
        var match=Regex.Match(key,@"^(\d+ )?([a-zA-Z ]+?)( \d+)?$");
        string value;
        if(match.Success && repositoryLabels.TryGetValue(match.Groups[2].Value,out value))
            return match.Groups[1].Value+value+match.Groups[3].Value;
        return null;
    }
    static bool Technical(string text){
        return Regex.IsMatch(text,@"(?i:https?://|www\.|@|\\|\b(?:win|ctrl|alt|shift)\s*\+)|^(?:\.?[\w-]+(?:[./][\w-]+)+/?|\.git\w+|[\w-]*\d[\w-]*|[A-Z]{2,5})$",RegexOptions.CultureInvariant);
    }
    static bool NeedsTranslation(string text,string language){
        if(Technical(text))return false;
        int latin=0,cyrillic=0,other=0;
        foreach(char c in text){
            if(c>='а'&&c<='я'||c>='А'&&c<='Я'||c=='ё'||c=='Ё')cyrillic++;
            else if(c>='a'&&c<='z'||c>='A'&&c<='Z')latin++;
            else if(char.IsLetter(c))other++;
        }
        if(language=="ru" && cyrillic>0 && (latin<10 || cyrillic*6>=latin))return false;
        if(language=="en" && cyrillic==0 && other<2)return false;
        return latin+cyrillic+other>=2;
    }
    static string TranslationUrl(string phrase,string language){
        return "https://translate.google.com/?sl=auto&tl="+language+"&text="+Uri.EscapeDataString(phrase)+"&op=translate";
    }
    static List<OcrSelection.Block> TranslationBlocks(IList<OcrWord> source,string language,out string[] local){
        var all=OcrSelection.Blocks(source);
        bool repo=language=="ru" && RepositoryScreen(all);
        var kept=new List<OcrSelection.Block>();
        var labels=new List<string>();
        foreach(var block in all){
            string s=block.Text;
            // A short OCR guess inside a Cyrillic heading can become a false translation.
            if(language=="ru" && Regex.IsMatch(s,@"^[a-zA-Z]{1,3}[.!?]?$")){
                bool above=false,below=false;
                foreach(var near in all){
                    if(Math.Abs(near.Bounds.Left-block.Bounds.Left)>block.RowHeight ||
                       Math.Abs(near.Bounds.Top-block.Bounds.Top)>2.5*block.RowHeight ||
                       !Regex.IsMatch(near.Text,@"[а-яА-ЯёЁ]{3}"))continue;
                    above|=near.Bounds.Bottom<=block.Bounds.Top;
                    below|=near.Bounds.Top>=block.Bounds.Bottom;
                }
                if(above && below)continue;
            }
            if(repo && Regex.IsMatch(s,@"^(?:main|master|src|docs|tests|site|wiki|license|readme|[a-z]+(?:-[a-z]+)+|[\w.-]+\s*/\s*[\w.-]+)$",RegexOptions.IgnoreCase))continue;
            string label=repo?LocalLabel(s):null;
            if(label==null && !NeedsTranslation(s,language))continue;
            kept.Add(block);
            labels.Add(label);
        }
        local=labels.ToArray();
        return kept;
    }
    void ShowTranslation(List<OcrSelection.Block> blocks,string[] result,string language){
        translatedBlocks=blocks;
        translatedSource=string.Join(Environment.NewLine,blocks.Select(b=>b.Text));
        translatedLines=result;
        PaintTranslation(language);
    }
    async void TranslatePage(string language){
        if(privateMode){Notice("Перевод отключён в локальном режиме");return;}
        if(showing || frozen==null || words.Count==0)return;
        CancelTranslation();ForgetTranslation();ink.Children.Clear();
        string[] resultLines;
        var lines=TranslationBlocks(PanelWords(),language,out resultLines);
        if(lines.Count==0){
            Strip(new Point(PanelCenter,PanelArea.Top+154),Label("Нет строк для перевода"),
                ActionButton(language=="ru"?"На английский":"На русский",delegate{TranslatePage(language=="ru"?"en":"ru");}));
            return;
        }
        var pendingLines=Enumerable.Range(0,lines.Count).Where(i=>resultLines[i]==null).ToArray();
        if(pendingLines.Length==0){ShowTranslation(lines,resultLines,language);return;}
        string phrase=string.Join("\n",pendingLines.Select(i=>lines[i].Text));
        if(phrase.Length>4500){Notice("Слишком много текста. Выдели часть экрана.");return;}
        int id=++serial;
        priming=homeReady=false;primeNav=0;
        translationAddress=TranslationUrl(phrase,language);
        Strip(new Point(PanelCenter,PanelArea.Top+154),Label("Перевожу…"),ActionButton("Отменить",ClearSelection));
        string script=@"(()=>{if(location.origin!=='https://translate.google.com')return '';
            const q=new URL(location.href).searchParams;
            if(q.get('text')!==decodeURIComponent('"+Uri.EscapeDataString(phrase).Replace("'","%27")+@"')||q.get('tl')!=='"+language+@"')return '';
            const output=document.querySelector('span[lang="+language+@"][jsname=jqKxS]');
            return output?encodeURIComponent(output.innerText):''})()";
        try{
            var core=await Engine();
            if(closed || id!=serial || privateMode)return;
            var view=web;
            StageWeb();
            core.IsMuted=true;
            core.Navigate(translationAddress);
            for(int i=0;i<60;i++){
                await Task.Delay(155);
                if(id!=serial || privateMode || view!=web || closed)return;
                if(!core.Source.StartsWith("https://translate.google.com/",StringComparison.Ordinal))continue;
                string current=core.Source;
                string result=await core.ExecuteScriptAsync(script);
                if(id!=serial || closed || privateMode || view!=web || core.Source!=current)return;
                if(result.Length<=2 || result.Length>100000 || result[0]!='"')continue;
                string value=Uri.UnescapeDataString(result.Substring(1,result.Length-2));
                var translated=value.Replace("\r","").Trim().Split('\n');
                if(translated.Length!=pendingLines.Length || translated.Any(string.IsNullOrWhiteSpace))continue;
                for(int j=0;j<pendingLines.Length;j++)resultLines[pendingLines[j]]=translated[j];
                ShowTranslation(lines,resultLines,language);return;
            }
        }catch(Exception){if(id==serial && boot!=null && boot.IsFaulted)Reset();}
        finally{
            if(id==serial && !closed){
                CancelTranslation();
                if(translatedLines==null)Strip(new Point(PanelCenter,PanelArea.Top+154),Label("Google не вернул перевод строк"),
                    ActionButton("Повторить",delegate{TranslatePage(language);}));
            }
        }
    }
    void PaintTranslation(string language){
        translationX=panX;translationY=panY;ink.RenderTransform=Transform.Identity;
        translatedLanguage=language;
        ink.IsHitTestVisible=!showOriginal;
        ink.Children.Clear();
        if(!showOriginal)for(int i=0;i<translatedLines.Length;i++){
            var block=translatedBlocks[i];
            Rect r=View(block.Bounds);
            if(r.Right<0 || r.Left>=host.Width || r.Bottom<0 || r.Top>=host.Height)continue;
            double rowHeight=block.RowHeight*r.Height/Math.Max(1,block.Bounds.Height);
            double pad=Math.Max(2,rowHeight*.32);
            double h=Math.Max(12,r.Height+pad+1.5);
            double max=Math.Min(host.Width-Math.Max(0,r.Left),r.Width*1.45+12);
            foreach(var other in words){
                if(block.Bounds.Contains(other.Bounds))continue;
                var near=View(other.Bounds);
                if(near.Top>=r.Bottom && near.Left<r.Right && near.Right>r.Left)h=Math.Max(1,Math.Min(h,near.Top-r.Top+pad-Math.Max(2,near.Height*.32)));
                if(near.Left>=r.Right && near.Top<r.Bottom && near.Bottom>r.Top)max=Math.Min(max,near.Left-r.Left-1);
            }
            max=Math.Max(18,max);
            bool paragraph=block.Rows>1;
            var line=new TextBlock{Text=translatedLines[i],FontSize=Math.Min(52,Math.Min(h*.72,rowHeight*.94)),Foreground=Brushes.White,
                TextWrapping=paragraph?TextWrapping.Wrap:TextWrapping.NoWrap,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            if(paragraph)max=Math.Max(18,Math.Min(max,r.Width+14));
            line.Measure(new Size(paragraph?max-10:double.PositiveInfinity,double.PositiveInfinity));
            double width=Math.Min(max,Math.Max(r.Width+10,line.DesiredSize.Width+12));
            if(paragraph){
                width=max;
                for(int n=0;n<5 && line.DesiredSize.Height>h && line.FontSize>10;n++){
                    line.FontSize=Math.Max(10,line.FontSize*.91);
                    line.Measure(new Size(width-10,double.PositiveInfinity));
                }
            }else if(line.DesiredSize.Width>width-10)
                line.FontSize=Math.Min(line.FontSize,Math.Max(10,line.FontSize*(width-10)/line.DesiredSize.Width));
            var box=new Border{ToolTip=translatedLines[i],ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(20,30,48)),Child=line,Padding=new Thickness(5,0,5,0),
                Width=width,Height=h,CornerRadius=new CornerRadius(4)};
            ink.Children.Add(box);Canvas.SetTop(box,r.Top-pad);Canvas.SetLeft(box,Clamp(r.Left-5,host.Width-width));
        }
        Strip(new Point(PanelCenter,PanelArea.Bottom-20),
            ActionButton(showOriginal?"Перевод":"Оригинал",delegate{showOriginal=!showOriginal;PaintTranslation(language);}),
            ActionButton(language=="ru"?"На английский":"На русский",delegate{TranslatePage(language=="ru"?"en":"ru");}),
            ActionButton("Копировать",delegate{sourceText=null;picked=showOriginal?translatedSource:string.Join(Environment.NewLine,translatedLines);CopyText();}),
            ActionButton("Закрыть",ClearSelection));
    }
}

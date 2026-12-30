using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;

// Display language follows Windows. The translation target ("lang" in settings)
// and the languages of recognized text are independent.
internal static class Ui {
    internal static bool Russian {get{return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";}}
    internal static string Language {get{return Russian?"ru":"en";}}

    // Load only in processes that actually request an English UI string.
    static readonly Lazy<Dictionary<string,string>> english=new Lazy<Dictionary<string,string>>(Read);
    static Dictionary<string,string> Read(){
        var strings=new Dictionary<string,string>(StringComparer.Ordinal);
        using(var reader=new StreamReader(typeof(Ui).Assembly.GetManifestResourceStream("English.tsv"))){
            string line;
            while((line=reader.ReadLine())!=null){
                var pair=line.Replace(@"\n","\n").Replace(@"\r","\r").Replace(@"\s"," ").Split('\t');
                if(pair.Length!=2 || pair[1].Length==0)throw new InvalidDataException("Invalid English.tsv row");
                strings.Add(pair[0],pair[1]);
            }
        }
        return strings;
    }

    internal static string T(string text){
        string value;
        return !Russian && english.Value.TryGetValue(text,out value)?value:text;
    }

    // Only the app's embedded, trusted XAML passes through here, before data binding.
    internal static string Markup(string source){
        if(Russian)return source;
        return Regex.Replace(source,@"=(['""])([^'""<>]*[А-Яа-яЁё][^'""<>]*)\1",m=>{
            string key=m.Groups[2].Value,value=T(key);
            return key==value?m.Value:"=\""+SecurityElement.Escape(value)+"\"";
        });
    }
}

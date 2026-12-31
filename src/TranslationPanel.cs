using System;
using ScreenPick;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

sealed partial class Motion {
    const int TranslationHitSize=38;
    const string TranslationPanelId="ScreenTranslation";
    Border translationPanel,translationDetailsPanel,translationStatusNote;
    StackPanel translationActions,translationFullActions,translationTools;
    Rectangle translationDivider;
    TextBox translationDetailsField;
    TextBlock translationLanguageLabel,translationDetailsLabel,translationStatusLabel;
    Ellipse translationOverflowDot;
    Grid translationActivity;
    Button translationOriginalButton,translationResultButton,translationLanguageButton,translationDetailsButton,
        translationCopyButton,translationMoreButton,translationStopButton,translationRetryButton,translationInfoButton,translationCloseButton;
    ContextMenu translationMenu;
    string panelLanguage,panelStatus;
    bool panelHasResult,panelOverflow,panelPeek,panelBusy,panelRetry,holdTranslationActivity;
    Rect panelAvailable=Rect.Empty,translationPanelBounds=Rect.Empty;

    Rect TranslationPanelBounds {get{return translationPanel==null || translationPanel.Parent!=tips || panelPeek?
        Rect.Empty:translationPanelBounds;}}
    string TranslationDetailsSelection {get{return translationDetailsField==null || !translationDetails ||
        translationDetailsPanel.Parent!=tips || panelPeek || translationDetailsField.SelectionLength==0?
        null:translationDetailsField.SelectedText;}}

    static void TranslationHelp(FrameworkElement element,string text){
        if(!Equals(element.ToolTip,text))element.ToolTip=text;
        if(AutomationProperties.GetHelpText(element)!=text)AutomationProperties.SetHelpText(element,text);
    }
    static void IdentifyTranslationAction(FrameworkElement element,string action,string label){
        AutomationProperties.SetAutomationId(element,TranslationPanelId+"."+action);
        AutomationProperties.SetName(element,label);
        TranslationHelp(element,label);
    }
    static TextBlock TranslationPanelLabel(string title){
        return new TextBlock{Text=title,FontSize=13.5,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
    }
    static Button TranslationPanelButton(string id,string label,object layout,double width,Action click){
        var button=new Button{Width=width,Height=TranslationHitSize,Margin=new Thickness(0),Content=layout};
        button.SetResourceReference(FrameworkElement.StyleProperty,"TranslationAction");
        IdentifyTranslationAction(button,id,label);
        button.Click+=delegate{click();};
        return button;
    }
    static void SelectTranslationAction(Button button,bool selected){
        string tag=selected?"active":null;
        if(!Equals(button.Tag,tag))button.Tag=tag;
        string status=selected?Ui.T("Выбрано"):"";
        if(AutomationProperties.GetItemStatus(button)!=status)AutomationProperties.SetItemStatus(button,status);
    }
    static Ellipse TranslationDot(){
        var dot=new Ellipse{Width=5,Height=5,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Hidden};
        dot.SetResourceReference(Shape.FillProperty,"Soft");
        return dot;
    }

    void CreateTranslationPanel(){
        translationActions=new StackPanel{Orientation=Orientation.Horizontal};
        KeyboardNavigation.SetTabNavigation(translationActions,KeyboardNavigationMode.Continue);
        KeyboardNavigation.SetDirectionalNavigation(translationActions,KeyboardNavigationMode.Contained);
        translationFullActions=new StackPanel{Orientation=Orientation.Horizontal};
        translationTools=new StackPanel{Orientation=Orientation.Horizontal};
        translationPanel=new Border{Child=translationActions,Padding=new Thickness(4),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(23),UseLayoutRounding=true,ClipToBounds=true};
        translationPanel.SetResourceReference(Border.BackgroundProperty,"Panel");
        translationPanel.SetResourceReference(Border.BorderBrushProperty,"Separator");
        AutomationProperties.SetAutomationId(translationPanel,TranslationPanelId);
        AutomationProperties.SetName(translationPanel,Ui.T("Перевод экрана"));

        translationOriginalButton=TranslationPanelButton("Original",Ui.T("Оригинал"),TranslationPanelLabel(Ui.T("Оригинал")),82,
            ()=>ChooseTranslationView(true));
        translationResultButton=TranslationPanelButton("Result",Ui.T("Перевод"),TranslationPanelLabel(Ui.T("Перевод")),78,
            ()=>ChooseTranslationView(false));
        translationLanguageLabel=TranslationPanelLabel(Ui.T("Русский"));
        var languageContent=new StackPanel{Orientation=Orientation.Horizontal};
        languageContent.Children.Add(translationLanguageLabel);
        var arrow=Tabler.ButtonSymbol(Tabler.ChevronUp,10);
        arrow.Margin=new Thickness(6,1,0,0);
        languageContent.Children.Add(arrow);
        translationLanguageButton=TranslationPanelButton("Language",Ui.T("Язык перевода"),languageContent,94,
            ()=>OpenTranslationMenu(translationLanguageButton,false));
        var separator=new Rectangle{Width=1,Height=18,Margin=new Thickness(5,0,5,0)};
        separator.SetResourceReference(Shape.FillProperty,"Separator");

        translationOverflowDot=TranslationDot();
        translationOverflowDot.Margin=new Thickness(4,0,0,0);
        var detailsContent=new StackPanel{Orientation=Orientation.Horizontal};
        translationDetailsLabel=TranslationPanelLabel(Ui.T("Весь текст"));
        detailsContent.Children.Add(translationDetailsLabel);
        detailsContent.Children.Add(translationOverflowDot);
        translationDetailsButton=TranslationPanelButton("Details",Ui.T("Весь текст"),detailsContent,90,ToggleTranslationDetails);
        translationCopyButton=TranslationPanelButton("Copy",Ui.T("Копировать"),Tabler.ButtonSymbol(Tabler.Copy,15),
            TranslationHitSize,CopyScreenTranslation);
        foreach(var item in new UIElement[]{translationOriginalButton,translationResultButton,translationLanguageButton})
            translationFullActions.Children.Add(item);
        foreach(var item in new UIElement[]{translationDetailsButton,translationCopyButton,separator})
            translationTools.Children.Add(item);
        var more=Tabler.ButtonSymbol(Tabler.Dots,16);
        var stop=new Grid();
        var ring=Tabler.ButtonSymbol(Tabler.Circle,18);
        var arc=Geometry.Parse("M12 3A9 9 0 1 1 3 12");
        var spin=new RotateTransform();
        ring.RenderTransformOrigin=new Point(.5,.5);
        ring.RenderTransform=spin;
        ring.IsVisibleChanged+=delegate{
            bool moving=ring.IsVisible && animate.IsChecked==true && SystemParameters.ClientAreaAnimation;
            ring.Data=moving?arc:Tabler.Circle;
            spin.BeginAnimation(RotateTransform.AngleProperty,moving?
                new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(920)){RepeatBehavior=RepeatBehavior.Forever}:null);
        };
        stop.Children.Add(ring);
        var square=new Path{Style=null,Data=Tabler.Square,Width=8,Height=8,Stretch=Stretch.Uniform};
        square.SetResourceReference(Shape.FillProperty,"InkColor");
        stop.Children.Add(square);
        translationMoreButton=TranslationPanelButton("More",Ui.T("Действия с переводом"),more,
            TranslationHitSize,()=>OpenTranslationMenu(translationMoreButton,true));
        translationStopButton=TranslationPanelButton("Stop",Ui.T("Остановить перевод"),stop,
            TranslationHitSize,StopScreenTranslation);
        translationRetryButton=TranslationPanelButton("Retry",Ui.T("Повторить пропущенное"),Tabler.ButtonSymbol(Tabler.Refresh,15),
            TranslationHitSize,()=>TranslatePage(panelLanguage,true));
        translationCloseButton=TranslationPanelButton("Close",Ui.T("Скрыть перевод экрана"),Tabler.ButtonSymbol(Tabler.Close,13),
            TranslationHitSize,ClearSelection);

        translationInfoButton=TranslationPanelButton("Status",Ui.T("Состояние перевода"),
            Tabler.ButtonSymbol(Tabler.InfoCircle,16),TranslationHitSize,
            OpenTranslationStatus);
        translationActivity=new Grid{Width=TranslationHitSize,Background=Brushes.Transparent};
        translationDivider=new Rectangle{Width=1,Height=18};
        translationDivider.SetResourceReference(Shape.FillProperty,"Separator");
        translationActivity.Children.Add(translationDivider);
        translationActivity.MouseLeave+=delegate{holdTranslationActivity=false;ShowTranslationActivity();};
        foreach(var item in new[]{translationStopButton,translationRetryButton,translationInfoButton})translationActivity.Children.Add(item);
        foreach(var item in new UIElement[]{translationFullActions,translationMoreButton,translationActivity,translationTools,translationCloseButton})
            translationActions.Children.Add(item);
    }

    Rect UpdateTranslationPanel(string language,bool busy,bool hasResult,bool canRetry,string status=null){
        if(translationPanel==null)CreateTranslationPanel();
        if(translationPanel.Parent!=tips){tips.Children.Clear();tips.Children.Add(translationPanel);}
        panelHasResult=hasResult;
        panelLanguage=language;
        string target=language=="en"?"English":Ui.T("Русский");
        if(translationLanguageLabel.Text!=target)translationLanguageLabel.Text=target;
        TranslationHelp(translationLanguageButton,Ui.T("Язык перевода: ")+target);
        if(AutomationProperties.GetName(translationLanguageButton)!=Ui.T("Язык перевода: ")+target)
            AutomationProperties.SetName(translationLanguageButton,Ui.T("Язык перевода: ")+target);
        translationResultButton.IsEnabled=translationCopyButton.IsEnabled=translationDetailsButton.IsEnabled=hasResult;
        translationOriginalButton.IsEnabled=hasResult;
        translationLanguageButton.IsEnabled=translationMoreButton.IsEnabled=hasResult || CanRetryTranslation;
        SelectTranslationAction(translationOriginalButton,showOriginal);
        TranslationHelp(translationCopyButton,translationDetails?Ui.T("Копировать выделение или весь текст"):
            showOriginal?Ui.T("Копировать оригинал"):Ui.T("Копировать перевод"));
        SelectTranslationAction(translationResultButton,!showOriginal);
        string details=translationDetails?Ui.T("К экрану"):Ui.T("Весь текст");
        if(translationDetailsLabel.Text!=details){
            translationDetailsLabel.Text=details;
            AutomationProperties.SetName(translationDetailsButton,details);
            SetTranslationPanelOverflow(panelOverflow);
        }
        if(panelBusy && !busy && translationActivity.IsMouseOver)holdTranslationActivity=true;
        if(panelBusy && !busy && translationStopButton.IsKeyboardFocused)
            (translationLanguageButton.IsVisible?translationLanguageButton:translationMoreButton).Focus();
        panelBusy=busy;
        panelRetry=canRetry;
        SetTranslationPanelStatus(status??(busy?(translatedBlocks==null?Ui.T("Распознаю текст…"):TranslationStage):
            canRetry?Ui.T("Есть пропуски"):null));
        ShowTranslationActivity();
        LayoutTranslationPanel();
        LayoutTranslationStatus();
        return TranslationPanelBounds;
    }

    string TranslationStage {get{return UseLocalTranslation?Ui.T("Перевожу на этом ПК…"):Ui.T("Перевожу через Google…");}}
    void MarkTranslationStarted(){
        if(!panelBusy)return;
        SetTranslationPanelStatus(TranslationStage);
        LayoutTranslationStatus();
    }

    bool ShowTranslationStatus {get{return !panelBusy && !panelHasResult && !string.IsNullOrEmpty(panelStatus);}}
    void LayoutTranslationStatus(){
        // Native labels and protected text can arrive before the first translated block.
        bool waiting=panelBusy && !translationDetails && !showOriginal && (translatedLines==null ||
            !translatedLines.Where((s,i)=>s!=null && s!=translatedBlocks[i].Text).Any());
        if(!waiting && !ShowTranslationStatus){
            if(translationStatusNote!=null)tips.Children.Remove(translationStatusNote);
            return;
        }
        var area=PanelArea;
        if(translationStatusNote==null){
            translationStatusLabel=Label(panelStatus);
            AutomationProperties.SetLiveSetting(translationStatusLabel,AutomationLiveSetting.Polite);
            translationStatusNote=new Border{Child=translationStatusLabel,CornerRadius=new CornerRadius(12),
                BorderThickness=new Thickness(1),IsHitTestVisible=false};
            translationStatusNote.SetResourceReference(Border.BackgroundProperty,"Panel");
            translationStatusNote.SetResourceReference(Border.BorderBrushProperty,"Separator");
        }
        translationStatusLabel.Text=panelStatus;
        translationStatusNote.MaxWidth=Math.Min(360,Math.Max(1,area.Width-16));
        translationStatusNote.Measure(new Size(translationStatusNote.MaxWidth,double.PositiveInfinity));
        var size=translationStatusNote.DesiredSize;
        Canvas.SetLeft(translationStatusNote,area.Left+(area.Width-size.Width)*.5);
        Canvas.SetTop(translationStatusNote,Math.Max(area.Top,translationPanelBounds.Top-size.Height-6));
        translationStatusNote.Visibility=panelPeek?Visibility.Hidden:Visibility.Visible;
        if(translationStatusNote.Parent!=tips)tips.Children.Add(translationStatusNote);
    }

    void LayoutTranslationPanel(){
        if(translationPanel==null)return;
        var area=PanelArea;
        if(area==panelAvailable)return;
        panelAvailable=area;
        if(translationMenu!=null)translationMenu.IsOpen=false;
        const int surround=10;
        double full=translationFullActions.Children.Cast<FrameworkElement>().Concat(translationTools.Children.Cast<FrameworkElement>())
            .Sum(item=>item.Width+item.Margin.Left+item.Margin.Right)
            +2*TranslationHitSize+surround;
        bool compact=area.Width<full+12;
        translationTools.Visibility=translationFullActions.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        translationMoreButton.Visibility=compact?Visibility.Visible:Visibility.Collapsed;
        double hit=compact?Math.Max(1,Math.Min(TranslationHitSize,(area.Width-surround)/3)):TranslationHitSize;
        translationActivity.Width=translationMoreButton.Width=translationCloseButton.Width=hit;
        translationStopButton.Width=translationRetryButton.Width=translationInfoButton.Width=hit;
        double width=Math.Min(area.Width,compact?3*hit+surround:full);
        double height=Math.Min(area.Height,TranslationHitSize+surround);
        translationPanel.Width=width;translationPanel.Height=height;
        translationPanel.Measure(new Size(width,height));
        translationPanelBounds=new Rect(area.Left+(area.Width-width)*.5,
            Math.Max(area.Top,area.Bottom-height-8),width,height);
        Canvas.SetLeft(translationPanel,translationPanelBounds.Left);
        Canvas.SetTop(translationPanel,translationPanelBounds.Top);
    }

    void SetTranslationPanelStatus(string status){
        if(translationPanel==null || panelStatus==status)return;
        panelStatus=status;
        TranslationHelp(translationInfoButton,status??Ui.T("Состояние перевода"));
        AutomationProperties.SetName(translationInfoButton,status??Ui.T("Состояние перевода"));
        TranslationHelp(translationStopButton,(status??Ui.T("Перевожу экран")).TrimEnd('…')+Ui.T(". Остановить перевод."));
        TranslationHelp(translationRetryButton,(status??Ui.T("Есть пропуски"))+Ui.T(". Повторить пропущенное."));
        UpdateTranslationMoreHint();
        ShowTranslationActivity();
    }

    void ShowTranslationActivity(){
        translationDivider.Visibility=!panelBusy && (holdTranslationActivity || !panelRetry &&
            (string.IsNullOrEmpty(panelStatus) || ShowTranslationStatus))?
            Visibility.Visible:Visibility.Hidden;
        translationStopButton.Visibility=panelBusy?Visibility.Visible:Visibility.Hidden;
        translationRetryButton.Visibility=!panelBusy && !holdTranslationActivity && panelRetry?Visibility.Visible:Visibility.Hidden;
        translationInfoButton.Visibility=!panelBusy && !panelRetry && !holdTranslationActivity &&
            !ShowTranslationStatus && !string.IsNullOrEmpty(panelStatus)?
            Visibility.Visible:Visibility.Hidden;
    }

    void SetTranslationPanelOverflow(bool overflow){
        panelOverflow=overflow;
        if(translationOverflowDot==null)return;
        translationOverflowDot.Visibility=overflow && !translationDetails?Visibility.Visible:Visibility.Hidden;
        TranslationHelp(translationDetailsButton,translationDetails?Ui.T("К экрану"):overflow?Ui.T("Часть перевода доступна во всём тексте"):Ui.T("Весь текст"));
        UpdateTranslationMoreHint();
    }

    void UpdateTranslationMoreHint(){
        string help=panelOverflow?Ui.T("Часть перевода доступна во всём тексте. "):"";
        TranslationHelp(translationMoreButton,help+(panelStatus??Ui.T("Действия с переводом")));
    }

    void ChooseTranslationView(bool original){
        if(!panelHasResult || showOriginal==original)return;
        showOriginal=original;
        PaintTranslation(panelLanguage);
    }

    void ToggleTranslationDetails(){
        if(!panelHasResult)return;
        translationDetails=!translationDetails;
        PaintTranslation(panelLanguage);
        if(translationDetails)FocusTranslationDetails();
        else (translationDetailsButton.IsVisible?translationDetailsButton:translationMoreButton).Focus();
    }

    static MenuItem TranslationMenuItem(string id,string label,Action action,bool? selected=null){
        var item=new MenuItem{Header=label,IsCheckable=selected.HasValue,IsChecked=selected.GetValueOrDefault()};
        IdentifyTranslationAction(item,id,label);
        item.Click+=delegate{action();};
        return item;
    }

    void OpenTranslationMenu(Button owner,bool compact){
        OpenTranslationPopup(owner,CreateTranslationMenu(compact));
    }

    ContextMenu CreateTranslationMenu(bool compact){
        var menu=new ContextMenu();
        if(compact){
            menu.Items.Add(TranslationMenuItem("More.Original",Ui.T("Оригинал"),()=>ChooseTranslationView(true),showOriginal));
            menu.Items.Add(TranslationMenuItem("More.Result",Ui.T("Перевод"),()=>ChooseTranslationView(false),!showOriginal));
            var details=TranslationMenuItem("More.Details",translationDetails?Ui.T("К экрану"):Ui.T("Весь текст"),ToggleTranslationDetails);
            if(panelOverflow && !translationDetails)TranslationHelp(details,Ui.T("Часть перевода доступна во всём тексте"));
            menu.Items.Add(details);
            menu.Items.Add(TranslationMenuItem("More.Copy",Ui.T("Копировать"),CopyScreenTranslation));
            foreach(MenuItem item in menu.Items)item.IsEnabled=panelHasResult;
            menu.Items.Add(new Separator{Template=(ControlTemplate)host.FindResource("TranslationSeparator")});
        }
        var russian=TranslationMenuItem("Language.Ru",Ui.T("Русский"),()=>ChooseTranslationLanguage("ru"),panelLanguage=="ru");
        var english=TranslationMenuItem("Language.En","English",()=>ChooseTranslationLanguage("en"),panelLanguage=="en");
        russian.IsEnabled=english.IsEnabled=CanRetryTranslation;
        menu.Items.Add(russian);
        menu.Items.Add(english);
        return menu;
    }

    void OpenTranslationStatus(){
        if(string.IsNullOrEmpty(panelStatus))return;
        var menu=new ContextMenu();
        menu.Items.Add(new MenuItem{Focusable=false,IsHitTestVisible=false,Header=new TextBlock{
            Text=panelStatus,TextWrapping=TextWrapping.Wrap,MaxWidth=220,Margin=new Thickness(0,8,0,8)}});
        OpenTranslationPopup(translationInfoButton,menu);
    }

    void OpenTranslationPopup(Button owner,ContextMenu menu){
        if(translationMenu!=null)translationMenu.IsOpen=false;
        menu.PlacementTarget=owner;
        menu.Placement=PlacementMode.Top;
        menu.VerticalOffset=-11;
        StyleTranslationPopup(menu);
        menu.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        menu.HorizontalOffset=(owner.ActualWidth-menu.DesiredSize.Width)/2;
        AutomationProperties.SetAutomationId(menu,TranslationPanelId+".Menu");
        menu.Closed+=delegate{
            if(translationMenu==menu)translationMenu=null;
            if(owner.IsVisible && !panelPeek && host.IsActive &&
                (Keyboard.FocusedElement==null || menu.IsKeyboardFocusWithin))owner.Focus();
        };
        menu.Opened+=delegate{
            owner.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                var choices=menu.Items.OfType<MenuItem>().Where(item=>item.IsEnabled && item.Focusable);
                var first=choices.FirstOrDefault(item=>item.IsChecked)??choices.FirstOrDefault();
                if(menu.IsOpen){
                    if(first!=null)first.Focus();else menu.Focus();
                }
            }));
        };
        translationMenu=menu;
        menu.IsOpen=true;
    }

    void StyleTranslationPopup(ContextMenu menu){
        menu.Template=(ControlTemplate)host.FindResource("TranslationMenu");
        menu.HasDropShadow=false;
        menu.UseLayoutRounding=true;
        menu.FontFamily=host.FontFamily;
        menu.FontSize=14;
        menu.Foreground=(Brush)host.FindResource("InkColor");
        foreach(var key in new[]{"Panel","Separator","Highlight","Soft"})menu.Resources[key]=host.FindResource(key);
        foreach(var item in menu.Items.OfType<MenuItem>()){
            item.Template=(ControlTemplate)host.FindResource("TranslationOption");
            item.FocusVisualStyle=null;
            item.Foreground=menu.Foreground;
            if(item.Focusable)item.Cursor=Cursors.Hand;
            if(Equals(item.ToolTip,item.Header))item.ToolTip=null;
        }
    }

    void ChooseTranslationLanguage(string language){
        if(language!=panelLanguage)TranslatePage(language,changeTarget:true);
    }

    void PlaceTranslationDetails(Rect area,string text){
        if(TranslationPanelBounds.IsEmpty)return;
        if(translationDetailsField==null){
            translationDetailsField=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                FontSize=15,BorderThickness=new Thickness(0),Padding=new Thickness(10),
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            translationDetailsField.SetResourceReference(TextBox.SelectionBrushProperty,"SearchFocus");
            translationDetailsField.SetResourceReference(Control.ForegroundProperty,"InkColor");
            translationDetailsField.SetResourceReference(Control.BackgroundProperty,"Panel");
            if(!SystemParameters.HighContrast)
                translationDetailsField.Resources[typeof(ScrollBar)]=host.FindResource("TranslationScroll");
            var menu=new ContextMenu();
            var copy=TranslationMenuItem("Text.Copy",Ui.T("Копировать"),CopyScreenTranslation);
            menu.Items.Add(copy);
            menu.Items.Add(TranslationMenuItem("Text.SelectAll",Ui.T("Выделить всё"),translationDetailsField.SelectAll));
            StyleTranslationPopup(menu);
            menu.Opened+=delegate{copy.IsEnabled=translationDetailsField.SelectionLength>0;};
            translationDetailsField.ContextMenu=menu;
            AutomationProperties.SetAutomationId(translationDetailsField,TranslationPanelId+".Text");
            translationDetailsPanel=new Border{Child=translationDetailsField,CornerRadius=new CornerRadius(10),
                BorderThickness=new Thickness(1),Padding=new Thickness(8)};
            translationDetailsPanel.SetResourceReference(Border.BackgroundProperty,"Panel");
            translationDetailsPanel.SetResourceReference(Border.BorderBrushProperty,"Separator");
        }
        if(translationDetailsField.Text!=text){
            int start=translationDetailsField.SelectionStart;
            string selection=translationDetailsField.SelectedText;
            double offset=translationDetailsField.VerticalOffset;
            translationDetailsField.Text=text;
            int length=selection.Length;
            if(length>0 && (start>text.Length-length || string.CompareOrdinal(text,start,selection,0,length)!=0)){
                int match=text.IndexOf(selection,StringComparison.Ordinal);
                if(match>=0 && text.IndexOf(selection,match+1,StringComparison.Ordinal)<0)start=match;
                else length=0;
            }
            translationDetailsField.Select(Math.Min(start,text.Length),length);
            translationDetailsField.ScrollToVerticalOffset(offset);
        }
        AutomationProperties.SetName(translationDetailsField,showOriginal?Ui.T("Исходный текст"):Ui.T("Исходные строки и перевод"));
        double width=Math.Min(710,Math.Max(1,area.Width-20));
        double height=Math.Max(1,Math.Min(area.Height*.7,TranslationPanelBounds.Top-area.Top-24));
        translationDetailsPanel.Width=width;translationDetailsPanel.Height=height;
        Canvas.SetLeft(translationDetailsPanel,area.Left+(area.Width-width)*.5);
        Canvas.SetTop(translationDetailsPanel,Math.Max(area.Top+8,TranslationPanelBounds.Top-height-8));
        if(translationDetailsPanel.Parent!=tips)tips.Children.Add(translationDetailsPanel);
    }
    void FocusTranslationDetails(){
        if(translationDetailsField!=null && translationDetailsPanel.Parent==tips)translationDetailsField.Focus();
    }
    void RemoveTranslationDetails(){
        if(translationDetailsPanel!=null)tips.Children.Remove(translationDetailsPanel);
    }
    void SetTranslationPanelPeek(bool peek){
        panelPeek=peek;
        if(translationMenu!=null)translationMenu.IsOpen=false;
        if(translationPanel!=null)translationPanel.Visibility=peek?Visibility.Hidden:Visibility.Visible;
        if(translationDetailsPanel!=null)translationDetailsPanel.Visibility=peek?Visibility.Hidden:Visibility.Visible;
        if(translationStatusNote!=null)translationStatusNote.Visibility=peek?Visibility.Hidden:Visibility.Visible;
    }
    void RemoveTranslationPanel(){
        if(translationMenu!=null)translationMenu.IsOpen=false;
        if(translationPanel==null)return;
        RemoveTranslationDetails();
        translationDetailsPanel=null;translationDetailsField=null;
        tips.Children.Remove(translationPanel);
        if(translationStatusNote!=null)tips.Children.Remove(translationStatusNote);
        panelAvailable=translationPanelBounds=Rect.Empty;
        SetTranslationPanelStatus(null);
        panelHasResult=panelPeek=panelOverflow=panelBusy=panelRetry=holdTranslationActivity=false;
        ShowTranslationActivity();
        translationPanel.Visibility=Visibility.Visible;
        SetTranslationPanelOverflow(false);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    enum PickerKind { Chats, Projects, Commands }
    PickerKind picker;
    int highlighted;
    void Search()=>ShowPicker(PickerKind.Chats);
    void Pick(object sender,RoutedEventArgs e)=>ShowPicker(PickerKind.Projects);
    void ShowPicker(PickerKind kind)
    {
        Dismiss();
        picker=kind;
        SearchBar.Visibility=Visibility.Visible;
        QueryHint.Text=kind switch {PickerKind.Projects=>"Search projects",PickerKind.Commands=>"Search commands",_=>"Search"};
        Query.Clear();
        Filter(this,new());
        Query.Focus();
    }
    void OutsideSearch(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource==SearchBar) CloseSearch(sender,e);
    }
    void CloseSearch(object sender,RoutedEventArgs e)
    {
        if(SearchBar.Visibility!=Visibility.Visible) return;
        SearchBar.Visibility=Visibility.Collapsed;
        Query.Clear();
        Results.Children.Clear();
        Prompt.Focus();
    }
    void ClearSearch(object sender,RoutedEventArgs e) {Query.Clear();Query.Focus();}
    void ChangeProject(string key)
    {
        if(Current.General) { New(key);return; }
        string previous=Current.Folder;
        if(previous!=key)
        {
            Current.AllowWebForChat=false;
            Current.Folder=key;
            if(Current.Turns.Count>0 && !Save()) Current.Folder=previous;
        }
        collapsedProjects.Remove(Current.Folder);
        Folder.ToolTip=Primary(Current.Folder);
        UpdateMode();RefreshHistory();RevealComposer();
    }
    void Filter(object sender,RoutedEventArgs e)
    {
        if(SearchBar.Visibility!=Visibility.Visible)return;
        string term=Query.Text.Trim();
        bool empty=term.Length==0;
        QueryHint.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        ClearQuery.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        Results.Children.Clear();
        bool Match(string text)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
        void Result(string icon,string label,Action action,string? detail=null)
        {
            var b=Row(icon,label,()=>{CloseSearch(this,new());action();},detail??label);
            b.Height=38;
            b.MouseEnter+=(_,_)=>Highlight(Results.Children.IndexOf(b),false);
            Results.Children.Add(b);
        }
        if(picker==PickerKind.Projects)
        {
            ResultsHeading.Text="Projects";
            foreach(var key in OrderedProjects.Where(k=>Match(NameOf(k))||Match(Primary(k))))
                Result(key==Current.Folder?"\uE73E":"\uE8B7",NameOf(key),()=>ChangeProject(key),Primary(key));
            if(empty)
            {
                Result("\uE710","New project",()=>ProjectDialog(selectForCurrent:true));
                Result("\uE8E5","Open folder…",()=>AddProject(ProjectPicker,new()));
            }
        }
        else if(picker==PickerKind.Commands)
        {
            ResultsHeading.Text="Commands";
            foreach(var group in Menus.Append("Local actions"))
                foreach(var (text,action) in MenuActions(group,this))
                {
                    string label=text.Split('\t')[0];
                    if(action!=null && label!="-" && Match(label))Result("\uE756",label,action,group+" · "+label);
                }
        }
        else
        {
            ResultsHeading.Text=empty?"Recent chats":"Chats";
            if(empty) Result("\uE70F","New chat",NewCurrent);
            foreach(var chat in library.Chats.Where(Available).Where(c=>Match(c.Title) ||
                c.Turns.Any(t=>Match(t.Text)||t.Files.Any(Match))))
                Result(chat.General?"\uE8BD":"\uE943",chat.Title,()=>Open(chat),chat.General?"Chat":NameOf(chat.Folder));
        }
        if(Results.Children.Count==0) ResultsHeading.Text=picker==PickerKind.Projects?"No projects found":"No results";
        ResultsScroll.ScrollToTop();
        Highlight(0,false);
    }
    void Highlight(int index,bool scroll)
    {
        int count=Results.Children.Count;
        if(count==0)return;
        if(highlighted>=0 && highlighted<count) ((Button)Results.Children[highlighted]).Background=Brushes.Transparent;
        highlighted=(index+count)%count;
        var button=(Button)Results.Children[highlighted];
        button.Background=Paint("#393939");
        if(scroll)button.BringIntoView();
    }
    bool HandlePickerKey(KeyEventArgs e)
    {
        if(SearchBar.IsVisible)
        {
            if(e.Key==Key.Escape)CloseSearch(this,e);
            else if(e.Key is Key.Up or Key.Down)Highlight(highlighted+(e.Key==Key.Up?-1:1),true);
            else if(e.Key==Key.Enter && Results.Children.Count>0)
                ((Button)Results.Children[highlighted]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else return true;
            e.Handled=true;
            return true;
        }
        if(FindBar.IsVisible && e.Key is Key.Escape or Key.Enter)
        {
            if(e.Key==Key.Escape)CloseFind(this,e);
            else MoveMatch(Keyboard.Modifiers==ModifierKeys.Shift?-1:1);
            e.Handled=true;
            return true;
        }
        return false;
    }

    readonly List<(TextBox box,int start)> matches=[];
    int matchIndex;
    void ShowFind()
    {
        RevealComposer();
        FindBar.Visibility=Visibility.Visible;
        Conversation.Margin=new(0,40,0,0);
        FindText.Focus();FindText.SelectAll();
        FindChanged(this,new());
    }
    void CloseFind(object sender,RoutedEventArgs e)
    {
        if(FindBar.Visibility!=Visibility.Visible)return;
        FindBar.Visibility=Visibility.Collapsed;
        Conversation.Margin=new(0);
        foreach(var box in matches.Select(m=>m.box).Distinct()) box.Select(0,0);
        matches.Clear();Prompt.Focus();
    }
    void FindChanged(object sender,RoutedEventArgs e)
    {
        foreach(var box in matches.Select(m=>m.box).Distinct())box.Select(0,0);
        matches.Clear();
        string term=FindText.Text;
        if(term.Length>0 && firstBubble>0)LoadEarlier(firstBubble);
        if(term.Length>0)
            foreach(var bubble in Messages.Children.OfType<Border>())
                foreach(var box in ((StackPanel)bubble.Child).Children.OfType<TextBox>())
                    for(int i=0;(i=box.Text.IndexOf(term,i,StringComparison.OrdinalIgnoreCase))>=0;i+=term.Length)
                        matches.Add((box,i));
        matchIndex=-1; MoveMatch(1);
    }
    void MoveMatch(int by)
    {
        if(matches.Count==0) {MatchCount.Text=FindText.Text==""?"":"No matches";return;}
        if(matchIndex>=0)matches[matchIndex].box.Select(0,0);
        matchIndex=(matchIndex+by+matches.Count)%matches.Count;
        var (box,start)=matches[matchIndex];
        box.IsInactiveSelectionHighlightEnabled=true;
        box.Select(start,FindText.Text.Length);
        box.BringIntoView();
        MatchCount.Text=$"{matchIndex+1} / {matches.Count}";
    }
    void FindNext(object sender,RoutedEventArgs e)=>MoveMatch(1);
    void FindPrevious(object sender,RoutedEventArgs e)=>MoveMatch(-1);
}

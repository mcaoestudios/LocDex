using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace LocDex;

public partial class Shell
{
    async void ShowCommandSessions(){
        var chat=Current;
        if(chat.General || !Available(chat)){desktop.Notice(this,"Open a Code chat to view its command sessions.","Command sessions");return;}
        using var cancel=new CancellationTokenSource();
        var tools=ToolsFor(chat,cancel.Token,projectTask:true);
        if(tools==null)return;
        var body=new DockPanel();
        var controls=new StackPanel{Margin=new(0,8,0,0)};
        DockPanel.SetDock(controls,Dock.Bottom);body.Children.Add(controls);
        var sessions=new ComboBox{MinWidth=220,Margin=new(0,0,0,8)};
        var input=new TextBox{AcceptsReturn=true,Height=64,TextWrapping=TextWrapping.Wrap,MaxLength=16000,Margin=new(0,4,0,8)};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal};
        controls.Children.Add(sessions);controls.Children.Add(new TextBlock{Text="Standard input (include a newline when the program expects Enter)"});
        controls.Children.Add(input);controls.Children.Add(buttons);
        var output=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};body.Children.Add(output);
        var window=new Window{Owner=this,Title="Command sessions · "+chat.Title,Width=850,Height=600};
        bool busy=false;
        async Task Action(string tool){
            if(busy || !ReferenceEquals(Current,chat))return;
            busy=true;buttons.IsEnabled=false;
            try{
                var arguments=tool=="list_commands"?"{}":JsonSerializer.Serialize(new{session_id=sessions.SelectedItem as string??"",text=input.Text});
                output.Text=await tools.Execute(tool,arguments,cancel.Token);
                if(tool=="write_command_input")input.Clear();
                string? selected=sessions.SelectedItem as string;
                sessions.ItemsSource=tools.Commands.Ids();
                if(selected!=null && sessions.Items.Contains(selected))sessions.SelectedItem=selected;
                else if(sessions.Items.Count>0)sessions.SelectedIndex=0;
            }catch(OperationCanceledException){}
            finally{busy=false;buttons.IsEnabled=true;}
        }
        foreach(var choice in new[]{("Refresh","list_commands"),("Poll output","poll_command"),("Send input","write_command_input"),("Stop command","stop_command")}){
            var button=new Button{Content=choice.Item1,Margin=new(0,0,8,0)};
            button.Click+=async(_,_)=>await Action(choice.Item2);buttons.Children.Add(button);
        }
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed+=(_,_)=>{cancel.Cancel();closed.TrySetResult();};
        StyleDialog(window,body);window.Show();
        await Action("list_commands");
        // The window owns this token source until closed.
        await closed.Task;
    }
}

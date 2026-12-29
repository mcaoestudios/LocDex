using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace LocDex;
public partial class Shell
{
    Border? basaltUpdateCard;
    void ShowBasaltRelease(BasaltRelease release){
        if(!IsLoaded || closing)return;

        if(basaltUpdateCard!=null)Root.Children.Remove(basaltUpdateCard);
        var body=new StackPanel();
        var title=new TextBlock{Text=$"Basalt {release.Version} is available",FontSize=16,
            FontWeight=FontWeights.SemiBold,Foreground=Paint("#FFFFFF")};
        AutomationProperties.SetLiveSetting(title,AutomationLiveSetting.Polite);
        body.Children.Add(title);
        var status=new TextBlock{Text="Install the update and migrate your current profile.",TextWrapping=TextWrapping.Wrap,
            Foreground=Paint("#BEBEBE"),Margin=new(0,8,0,12)};
        body.Children.Add(status);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var install=new Button{Content="Install Basalt update",Padding=new(12,7,12,7)};
        var dismiss=new Button{Content="Later",Margin=new(0,0,8,0)};
        var card=new Border{Child=body,Background=Paint("#272727"),BorderBrush=Paint("#484848"),
            BorderThickness=new(1),CornerRadius=new(16),Padding=new(18),Margin=new(16),
            Width=400,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom};
        basaltUpdateCard=card;
        dismiss.Click+=(_,_)=>{Root.Children.Remove(card);if(basaltUpdateCard==card)basaltUpdateCard=null;};
        install.Click+=async (_,_)=>{
            if(EngineBusy || checkingBasaltRelease){
                status.Text="Wait for engine setup to finish, then click Install.";
                return;
            }
            if(Basalt.Engine!="Basalt"){
                status.Text="Select Basalt in Models to install this update.";
                return;
            }
            install.IsEnabled=dismiss.IsEnabled=false;
            status.Text="Downloading Basalt, migrating your profile and validating the installation…";
            try{
                await InstallBasaltRelease();
                status.Text=basaltReleaseStatus;
                if(CurrentUpdate!=null){
                    install.Content="Review updated profile";
                    var review=new Button{Content="Review updated profile",Margin=new(8,0,0,0)};
                    review.Click+=async (_,_)=>await ReviewProfileUpdate();
                    actions.Children.Add(review);
                }
            }finally{
                dismiss.IsEnabled=true;
                install.IsEnabled=false;
            }
        };
        actions.Children.Add(dismiss);
        actions.Children.Add(install);
        body.Children.Add(actions);
        Grid.SetColumnSpan(card,2);
        Panel.SetZIndex(card,5);
        Root.Children.Add(card);
    }
}

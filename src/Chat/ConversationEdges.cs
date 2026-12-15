using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    // Clip only the lines intersecting the viewport. Leave the scroll range and
    // the position of the last message unchanged, including at fractional DPI.
    void FitConversationLines()
    {
        if(!Conversation.IsVisible || Conversation.ViewportHeight<=0)return;
        double top=0,bottom=Conversation.ViewportHeight;
        void Visit(FrameworkElement element)
        {
            if(!element.IsVisible || element.ActualHeight<=0)return;
            double y=element.TranslatePoint(new Point(),Conversation).Y;
            double end=y+element.ActualHeight;
            if(end<=0 || y>=Conversation.ViewportHeight || (y>=0 && end<=Conversation.ViewportHeight))return;
            if(element is TextBox box && box.Text.Length>0)
            {
                Rect LineAt(double edge)
                {
                    int index=box.GetCharacterIndexFromPoint(new Point(3,edge-y),true);
                    return index<0 ? Rect.Empty : box.GetRectFromCharacterIndex(index);
                }
                if(y<0)
                {
                    var line=LineAt(0);
                    if(!line.IsEmpty && y+line.Top<0)top=Math.Max(top,y+line.Bottom);
                }
                if(end>Conversation.ViewportHeight)
                {
                    var line=LineAt(Conversation.ViewportHeight);
                    if(!line.IsEmpty && y+line.Bottom>Conversation.ViewportHeight)bottom=Math.Min(bottom,y+line.Top);
                }
            }
            else if(element is Border {Child:FrameworkElement child})Visit(child);
            else if(element is Panel panel)
            {
                foreach(FrameworkElement item in panel.Children)Visit(item);
            }
            else if(element is Button or TextBlock)
            {
                if(y<0)top=Math.Max(top,end);
                if(end>Conversation.ViewportHeight)bottom=Math.Min(bottom,y);
            }
        }
        Visit(Messages);
        var origin=Conversation.TranslatePoint(new Point(0,top),Messages);
        Messages.Clip=top<=0 && bottom>=Conversation.ViewportHeight ? null :
            new RectangleGeometry(new Rect(0,origin.Y,Messages.ActualWidth,Math.Max(0,bottom-top)));
    }
}

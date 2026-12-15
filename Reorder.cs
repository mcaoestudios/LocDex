using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LocDex;

public partial class Shell
{
    // Keep the storage order of chats chronological for recent chats and search.
    // A new, unranked chat appears above manually sorted siblings.
    IEnumerable<Chat> OrderedChatRows(IEnumerable<Chat> chats) =>
        chats.OrderByDescending(c=>c.Pinned).ThenBy(c=>c.SidebarOrder);

    IEnumerable<string> OrderedProjectRows(IEnumerable<string> folders) =>
        folders.OrderByDescending(library.Pins.Contains);

    sealed record SidebarEntry(string Folder,Chat? Chat,string? SavedId=null) {public bool Project=>Chat==null && SavedId==null;}
    const string SidebarFormat="LocDex.SidebarMove";
    SidebarEntry? draggingEntry;
    InsertionLine? insertionLine;

    sealed class InsertionLine(FrameworkElement row,bool below,double left):Adorner(row)
    {
        protected override void OnRender(DrawingContext context)
        {
            double y=below?AdornedElement.RenderSize.Height-1:1;
            context.DrawLine(new Pen(Brushes.LightGray,2),new(left,y),new(AdornedElement.RenderSize.Width-4,y));
        }
    }

    void ClearInsertion()
    {
        if(insertionLine==null)return;
        (VisualTreeHelper.GetParent(insertionLine) as AdornerLayer)?.Remove(insertionLine);
        insertionLine=null;
    }

    void WireReorder(FrameworkElement row,string folder,Chat? chat,string? savedId=null)
    {
        var entry=new SidebarEntry(folder,chat,savedId);
        row.Tag=entry;
        row.AllowDrop=true;
        // The last child is the label button. The quick action buttons keep
        // their existing clicks, even when the pointer shifts slightly.
        var label=row is Panel panel?panel.Children.Cast<UIElement>().Last():row;
        Point? origin=null;
        label.PreviewMouseLeftButtonDown+=(_,e)=>origin=e.GetPosition(row);
        label.PreviewMouseLeftButtonUp+=(_,_)=>origin=null;
        label.PreviewMouseMove+=(_,e)=>{
            if(origin is not Point down || e.LeftButton!=MouseButtonState.Pressed || !label.IsMouseCaptured)return;
            Vector delta=e.GetPosition(row)-down;
            if(Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance &&
               Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance)return;
            origin=null;
            e.Handled=true;
            label.ReleaseMouseCapture();
            draggingEntry=entry;
            row.Opacity=.45;
            try
            {
                // Carry no paths or user text outside this window.
                DragDrop.DoDragDrop(row,new DataObject(SidebarFormat,"move"),DragDropEffects.Move);
            }
            finally
            {
                row.Opacity=1;
                draggingEntry=null;
                ClearInsertion();
            }
        };
        row.PreviewDragLeave+=(_,_)=>ClearInsertion();
        row.PreviewDragOver+=(_,e)=>SidebarDrag(row,entry,e,false);
        row.PreviewDrop+=(_,e)=>SidebarDrag(row,entry,e,true);
    }

    void SidebarDrag(FrameworkElement row,SidebarEntry hovered,DragEventArgs e,bool drop)
    {
        if(draggingEntry is not {} source || !e.Data.GetDataPresent(SidebarFormat,false))return;
        e.Handled=true;
        e.Effects=DragDropEffects.None;
        ClearInsertion();
        if(!drop && History.Parent is ScrollViewer scroll)
        {
            double y=e.GetPosition(scroll).Y;
            if(y<20)scroll.LineUp();
            else if(y>scroll.ActualHeight-20)scroll.LineDown();
        }

        bool below=e.GetPosition(row).Y>=row.ActualHeight/2;
        var target=hovered;
        if(source.Project)
        {
            // A project moves together with its expanded chats.
            if(!hovered.Project)below=true;
            target=new SidebarEntry(hovered.Folder,null);
            if(below)
                row=History.Children.OfType<FrameworkElement>().LastOrDefault(r=>
                    r.Tag is SidebarEntry item && item.Folder==hovered.Folder)??row;
        }
        if(!CanReorder(source,target))return;
        if(drop)
        {
            if(MoveSidebarEntry(source,target,below))e.Effects=DragDropEffects.Move;
            return;
        }
        e.Effects=DragDropEffects.Move;
        if(AdornerLayer.GetAdornerLayer(row) is {} layer)
        {
            insertionLine=new InsertionLine(row,below,source.Chat is { General:false }?35:5){IsHitTestVisible=false};
            layer.Add(insertionLine);
        }
    }

    bool CanReorder(SidebarEntry source,SidebarEntry target)
    {
        if(inSettings)return false;
        if(archiveSource!=null)
        {
            if(ArchiveQuery.Text.Trim().Length!=0 || source.Project!=target.Project || source==target)return false;
            if(source.Project)return archiveIndex.Projects[source.Folder].Pinned==archiveIndex.Projects[target.Folder].Pinned;
            return source.Folder==target.Folder && source.SavedId!=null && target.SavedId!=null &&
                archiveIndex.Chats[source.SavedId].Pinned==archiveIndex.Chats[target.SavedId].Pinned;
        }
        if(source.Chat==null)
            return target.Chat==null && source.Folder!=target.Folder &&
                !library.Hidden.Contains(source.Folder) && !library.Hidden.Contains(target.Folder) &&
                library.ProjectSections.GetValueOrDefault(source.Folder)==library.ProjectSections.GetValueOrDefault(target.Folder) &&
                library.Pins.Contains(source.Folder)==library.Pins.Contains(target.Folder);
        return target.Chat is {} other && !ReferenceEquals(source.Chat,other) &&
            source.Chat.Section==other.Section && source.Chat.Pinned==other.Pinned && source.Chat.General==other.General &&
            source.Chat.Folder==other.Folder && Available(source.Chat) && Available(other);
    }

    bool MoveSidebarEntry(SidebarEntry source,SidebarEntry target,bool below)
    {
        if(!CanReorder(source,target))return false;
        static bool Move<T>(List<T> items,T from,T to,bool after)
        {
            int old=items.IndexOf(from), next=items.IndexOf(to);
            if(old<0 || next<0)return false;
            if(after)next++;
            if(old<next)next--;
            if(next==old)return false;
            items.RemoveAt(old);
            items.Insert(next,from);
            return true;
        }
        if(archiveSource!=null)
        {
            string key=ArchiveOrderKey(source.Project?null:source.Folder);
            var visible=History.Children.OfType<FrameworkElement>().Select(r=>r.Tag).OfType<SidebarEntry>()
                .Where(e=>source.Project?e.Project:!e.Project && e.Folder==source.Folder).Select(e=>e.SavedId??e.Folder).ToList();
            if(!Move(visible,source.SavedId??source.Folder,target.SavedId??target.Folder,below))return false;
            var prior=library.HistoryOrder.GetValueOrDefault(key);
            library.HistoryOrder[key]=visible;
            if(!Save())
            {
                if(prior==null)library.HistoryOrder.Remove(key);else library.HistoryOrder[key]=prior;
                return false;
            }
        }
        else if(source.Chat==null)
        {
            var original=library.Projects.ToList();
            if(!Move(library.Projects,source.Folder,target.Folder,below))return false;
            if(!Save())
            {
                library.Projects.Clear();
                library.Projects.AddRange(original);
                return false;
            }
        }
        else
        {
            var chat=source.Chat;
            var siblings=OrderedChatRows(library.Chats.Where(c=>!c.Archived && c.General==chat.General &&
                c.Folder==chat.Folder && c.Section==chat.Section && c.Pinned==chat.Pinned)).ToList();
            if(!Move(siblings,chat,target.Chat!,below))return false;
            var original=siblings.Select(c=>c.SidebarOrder).ToArray();
            for(int i=0;i<siblings.Count;i++)siblings[i].SidebarOrder=i;
            if(!Save())
            {
                for(int i=0;i<siblings.Count;i++)siblings[i].SidebarOrder=original[i];
                return false;
            }
        }
        RefreshHistory();
        return true;
    }
}

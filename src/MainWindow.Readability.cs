using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Efur.Desktop;

public partial class MainWindow
{
    private sealed record QuickDeleteView(Post Post);
    private void StyleFeedCard(Border card)
    {
        card.MaxWidth=680;card.Margin=new Thickness(8,4,8,24);card.CornerRadius=new CornerRadius(16);
        card.Background=Brush("#26272D");card.BorderBrush=Brush("#405C5A61");card.BorderThickness=new Thickness(1);
    }
    private Button PostDescription(Post post)
    {
        var panel=new StackPanel();var heading=new Grid();heading.ColumnDefinitions.Add(new ColumnDefinition());heading.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(24) });
        heading.Children.Add(Text(Locale.Get("description","Описание"),12,"#DFCEA6"));
        var rotation=new RotateTransform();
        var arrow=new System.Windows.Shapes.Path { Data=Geometry.Parse("M5,8 L10,13 L15,8"),Stroke=Brush("#DFCEA6"),StrokeThickness=1.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=20,Height=20,Stretch=Stretch.None,RenderTransformOrigin=new Point(.5,.5),RenderTransform=rotation };
        Grid.SetColumn(arrow,1);heading.Children.Add(arrow);panel.Children.Add(heading);
        var content=PostText(post,"i",15);content.LineHeight=22;content.TextTrimming=TextTrimming.CharacterEllipsis;content.MaxHeight=66;content.Margin=new Thickness(0,4,0,0);panel.Children.Add(content);
        var button=new Button { Content=panel,Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,2,0,4),HorizontalContentAlignment=HorizontalAlignment.Stretch,Tag="post-description" };
        System.Windows.Automation.AutomationProperties.SetAutomationId(button,"PostDescription");
        bool expanded=false;
        void Label() { string label=expanded?T("Свернуть описание","Collapse description"):T("Развернуть описание","Expand description");button.ToolTip=label;System.Windows.Automation.AutomationProperties.SetName(button,label); }
        button.Click+=(_,_)=> { expanded=!expanded;content.MaxHeight=expanded?double.PositiveInfinity:66;rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(expanded?180:0,TimeSpan.FromMilliseconds(Motion?120:0)));Label(); };
        Label();return button;
    }
    private void RefreshQuickDeleteActions()
    {
        var visited=new HashSet<DependencyObject>();
        void Visit(DependencyObject element)
        {
            if(!visited.Add(element))return;
            if(element is Button { Tag:QuickDeleteView view } button)button.Visibility=preferences.QuickDeleteMode&&OwnPost(view.Post)&&!view.Post.LocallyDeleted?Visibility.Visible:Visibility.Collapsed;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)Visit(VisualTreeHelper.GetChild(element,i));
        }
        Visit(FeedPanel);foreach(var page in history.Concat(mainFeedPages.Values))foreach(var element in page.Elements)Visit(element);
    }
}

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ZhihuPet
{
    internal static class AchievementArt
    {
        private static readonly Dictionary<string,DrawingImage> Images=new Dictionary<string,DrawingImage>();

        internal static Image Badge(Achievement achievement,bool lit,double size)
        {
            string key=achievement.Id+(lit ? "+" : "-");
            DrawingImage image;
            if (!Images.TryGetValue(key,out image)) {
                var drawing=new DrawingGroup();
                using (var d=drawing.Open()) {
                    Brush ink=Paper.ColorOf(lit ? achievement.Color : "#868686");
                    Brush paper=Paper.ColorOf(lit ? "#FFFBEB" : "#F5F5F5");
                    Brush shade=Paper.ColorOf(lit ? "#DCE4E6" : "#DCDCDC");
                    var edge=new Pen(ink,1.8) {LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                    d.DrawEllipse(shade,null,new Point(23,24),20,20);
                    d.DrawEllipse(paper,edge,new Point(22,22),20,20);
                    d.DrawEllipse(null,new Pen(shade,1),new Point(22,22),17.5,17.5);
                    Action<string> stroke=path=>d.DrawGeometry(null,edge,Geometry.Parse(path));
                    Action<string> fill=path=>d.DrawGeometry(ink,edge,Geometry.Parse(path));
                    switch (achievement.Id) {
                        case "first_meeting":
                            stroke("M9,27 Q15,24 22,28 Q29,24 35,27 L33,32 Q27,29 22,33 Q15,29 11,32 Z M22,28 L22,33 M13,20 L11,19 M22,11 L22,9 M30,15 L32,13");
                            fill("M16,23 A6,6 0 0 1 28,23 Q22,21 16,23 Z"); break;
                        case "world":
                            stroke("M12,25 L20,15 L30,19 L26,29 Z");
                            foreach (var p in new[]{new Point(12,25),new Point(20,15),new Point(30,19),new Point(26,29)})
                                d.DrawEllipse(ink,null,p,2.6,2.6);
                            break;
                        case "agreement":
                            stroke("M12,13 L25,13 L25,33 L18.5,28 L12,33 Z");
                            fill("M29,10 Q30,17 35,18 Q30,19 29,26 Q28,20 23,18 Q28,16 29,10 Z"); break;
                        case "catnip":
                            stroke("M11,21 L12,12 L18,16 Q22,14 25,16 L32,12 L32,22 Q33,30 23,31 Q13,32 11,24 Z M15,22 L18,22 M25,22 L28,21 M19,26 Q21,28 23,25 M10,25 L7,25 M31,24 L35,23");
                            break;
                        case "kungfu":
                            fill("M13,24 Q9,20 12,17 Q14,16 16,19 L15,16 Q14,11 18,12 Q19,8 22,11 Q25,8 27,12 L31,18 Q35,19 31,25 L27,28 L17,29 Z");
                            stroke("M17,29 L28,27 L30,31 L19,34 Z"); break;
                        case "run_11126":
                            stroke("M14,33 L18,12 Q22,9 26,13 Q29,15 33,12 L31,22 Q27,24 23,20 Q20,18 16,21 M10,28 L14,27 M9,31 L12,31"); break;
                        case "rich":
                            stroke("M25,14 Q30,12 33,16 L32,28 Q27,32 22,29 M27,21 Q30,21 33,19 M26,25 Q30,25 32,23");
                            d.DrawEllipse(paper,edge,new Point(19,23),8.5,10);
                            stroke("M15,20 L23,19 M19,20 L19,28"); break;
                        case "cheats":
                            stroke("M13,22 Q20,12 30,20 L35,16 L34,27 L29,24 Q20,33 13,22 Z M14,21 L8,20 M14,23 L9,26 M18,16 L22,12 L24,16");
                            d.DrawEllipse(ink,null,new Point(18,21),1.3,1.3); break;
                        case "bond_max":
                            stroke("M22,32 C19,29 10,24 11,18 C12,12 18,12 22,18 C26,12 33,13 33,19 C33,24 26,29 22,32 Z M14,19 Q15,15 18,17"); break;
                        case "zero_boredom":
                            stroke("M14,17 L29,10 L32,23 L20,28 Z M14,17 L32,23 M29,10 L20,28 C23,34 14,36 13,30 Q12,26 9,29"); break;
                        case "joy_max":
                            d.DrawEllipse(paper,edge,new Point(22,22),8,8);
                            stroke("M19,24 Q22,27 25,23 M21,9 L21,12 M32,12 L29,15 M34,22 L32,22 M30,31 L28,29 M22,33 L22,36 M12,31 L15,28 M9,22 L12,22 M12,12 L14,14");
                            break;
                    }
                }
                image=new DrawingImage(drawing); image.Freeze(); Images.Add(key,image);
            }
            return new Image {Source=image,Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
        }
    }

    public partial class DeskPanel
    {
        private StackPanel achievementGallery;

        private void BuildAchievementGallery(StackPanel body)
        {
            achievementGallery=body;
            body.Children.Clear();
            var unlocked=service.UnlockedAchievements();
            int count=Array.FindAll(Achievement.All,a=>unlocked.Contains(a.Id)).Length;
            var progress=Paper.Text("已解锁  "+count+" / "+Achievement.All.Length,13,Paper.Soft,true);
            progress.Margin=new Thickness(5,1,0,9); body.Children.Add(progress);
            var grid=new UniformGrid {Columns=2};
            grid.SizeChanged+=delegate {grid.Columns=grid.ActualWidth<420 ? 1 : 2;};
            body.Children.Add(grid);
            foreach (var achievement in Achievement.All) {
                bool lit=unlocked.Contains(achievement.Id);
                var row=new DockPanel {VerticalAlignment=VerticalAlignment.Center};
                var icon=AchievementArt.Badge(achievement,lit,39);
                icon.Margin=new Thickness(0,0,9,0); DockPanel.SetDock(icon,Dock.Left); row.Children.Add(icon);
                var words=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                words.Children.Add(Paper.Text(achievement.Name,16,lit ? Paper.Ink : Paper.Soft,true));
                if (lit) {
                    var detail=Paper.Text(achievement.Condition,12,Paper.Soft);
                    detail.Margin=new Thickness(0,3,0,0); words.Children.Add(detail);
                }
                row.Children.Add(words);
                var card=Paper.Card(row,new Thickness(10,8,10,8),lit ? Paper.White : Paper.ColorOf("#F5F5F5"),Paper.Line,8);
                card.MinHeight=60; card.Margin=new Thickness(1,1,5,5);
                AutomationProperties.SetName(card,achievement.Name);
                grid.Children.Add(card);
            }
        }

        private void RefreshAchievementGallery()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                if (!quitting && achievementGallery!=null && currentPage=="game" && gameSection==GameSection.Achievements)
                    BuildAchievementGallery(achievementGallery);
            }));
        }
    }
}

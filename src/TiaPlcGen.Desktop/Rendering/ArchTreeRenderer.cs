using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TiaPlcGen.Core.Generators;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Desktop.State;

namespace TiaPlcGen.Desktop.Rendering
{
    /// <summary>
    /// 独立高性能三层架构拓扑树渲染器（PLC -> 工位隔离模块 -> 执行器设备）：
    /// 全部使用静态冻结画刷（UiBrushes），单次遍历渲染，点击通过轻量回调通知视图，零重入、零卡顿。
    /// </summary>
    public static class ArchTreeRenderer
    {
        public static void Render(
            Canvas canvas,
            ScrollViewer scrollViewer,
            PlcProjectConfig plc,
            IDictionary<string, ActuatorTemplate> templates,
            ArchSelectedNodeKind selectedKind,
            SubDeviceConfig selectedStation,
            ActuatorConfig selectedActuator,
            Action onSelectPlcRoot,
            Action<SubDeviceConfig> onSelectStation,
            Action<SubDeviceConfig> onQuickAddDeviceToStation,
            Action<SubDeviceConfig, ActuatorConfig> onSelectActuator)
        {
            if (canvas == null || plc == null) return;
            canvas.Children.Clear();

            const double plcW = 280, plcH = 50, topY1 = 10;
            const double stW = 220, stH = 52, topY2 = 86;
            const double actW = 158, actH = 50, topY3 = 166;
            const double leafGap = 12, stationGroupGap = 26;

            var stations = plc.SubDevices;
            var stSpans = new List<double>(stations.Count);
            foreach (var st in stations)
            {
                int leafCnt = Math.Max(1, st.Actuators.Count);
                double leavesSpan = leafCnt * actW + (leafCnt - 1) * leafGap;
                stSpans.Add(Math.Max(stW, leavesSpan));
            }

            double totalTreeW = stSpans.Count > 0
                ? stSpans.Sum() + (stSpans.Count - 1) * stationGroupGap
                : plcW;
            totalTreeW = Math.Max(totalTreeW, plcW) + 48;

            double viewportW = scrollViewer != null && scrollViewer.ViewportWidth > 100
                ? scrollViewer.ViewportWidth - 4
                : (scrollViewer != null && scrollViewer.ActualWidth > 100 ? scrollViewer.ActualWidth - 24 : 1040);

            double canvasW = Math.Max(viewportW, totalTreeW);
            double targetH = stations.Any(s => s.Actuators.Count > 0) ? 228 : 154;

            if (Math.Abs(canvas.Width - canvasW) > 1) canvas.Width = canvasW;
            if (Math.Abs(canvas.Height - targetH) > 1) canvas.Height = targetH;

            double curX = (canvasW - (totalTreeW - 48)) / 2.0;
            var stCenterXs = new List<double>(stations.Count);

            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[i];
                double span = stSpans[i];
                double stCenterX = curX + span / 2.0;
                stCenterXs.Add(stCenterX);

                bool isStationInActivePath = (selectedKind == ArchSelectedNodeKind.Station && selectedStation == st)
                                          || (selectedKind == ArchSelectedNodeKind.Actuator && selectedStation == st);

                if (st.Actuators.Count > 0)
                {
                    double leavesTotalW = st.Actuators.Count * actW + (st.Actuators.Count - 1) * leafGap;
                    double leafStartX = stCenterX - leavesTotalW / 2.0;

                    for (int j = 0; j < st.Actuators.Count; j++)
                    {
                        var act = st.Actuators[j];
                        double ax = leafStartX + j * (actW + leafGap);
                        double aCenter = ax + actW / 2.0;

                        bool isActSelected = (selectedKind == ArchSelectedNodeKind.Actuator && selectedActuator == act);
                        DrawBranch(canvas, stCenterX, topY2 + stH, aCenter, topY3, 152,
                            isActSelected ? UiBrushes.Accent : UiBrushes.LineNormal,
                            isActSelected ? 2.2 : 1.5);

                        var actCard = BuildActuatorCard(plc, st, act, templates, actW, actH, isActSelected, onSelectActuator);
                        Canvas.SetLeft(actCard, ax);
                        Canvas.SetTop(actCard, topY3);
                        canvas.Children.Add(actCard);
                    }
                }

                bool isStExact = (selectedKind == ArchSelectedNodeKind.Station && selectedStation == st);
                var stCard = BuildStationCard(plc, st, stW, stH, isStExact, isStationInActivePath, onSelectStation, onQuickAddDeviceToStation);
                Canvas.SetLeft(stCard, stCenterX - stW / 2.0);
                Canvas.SetTop(stCard, topY2);
                canvas.Children.Add(stCard);

                curX += span + stationGroupGap;
            }

            double plcCenterX = stCenterXs.Count > 0
                ? (stCenterXs[0] + stCenterXs[stCenterXs.Count - 1]) / 2.0
                : canvasW / 2.0;

            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[i];
                bool highlight = (selectedStation == st && selectedKind != ArchSelectedNodeKind.PlcRoot);
                DrawBranch(canvas, plcCenterX, topY1 + plcH, stCenterXs[i], topY2, 72,
                    highlight ? UiBrushes.Accent : UiBrushes.LineNormal,
                    highlight ? 2.2 : 1.5);
            }

            bool isPlcSelected = (selectedKind == ArchSelectedNodeKind.PlcRoot);
            var plcCard = BuildPlcCard(plc, plcW, plcH, isPlcSelected, onSelectPlcRoot);
            Canvas.SetLeft(plcCard, plcCenterX - plcW / 2.0);
            Canvas.SetTop(plcCard, topY1);
            canvas.Children.Add(plcCard);
        }

        private static void DrawBranch(Canvas canvas, double x1, double y1, double x2, double y2, double midY, Brush stroke, double thickness)
        {
            var poly = new Polyline
            {
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false,
                Points = new PointCollection(4)
                {
                    new Point(x1, y1),
                    new Point(x1, midY),
                    new Point(x2, midY),
                    new Point(x2, y2)
                }
            };
            Panel.SetZIndex(poly, 0);
            canvas.Children.Add(poly);

            var dot = new Ellipse { Width = 5, Height = 5, Fill = stroke, IsHitTestVisible = false };
            Canvas.SetLeft(dot, x2 - 2.5);
            Canvas.SetTop(dot, y2 - 3);
            Panel.SetZIndex(dot, 1);
            canvas.Children.Add(dot);
        }

        private static FrameworkElement BuildPlcCard(PlcProjectConfig plc, double w, double h, bool isSelected, Action onClick)
        {
            var bd = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(8),
                Background = isSelected ? UiBrushes.AccentDark : UiBrushes.DarkNavy,
                BorderBrush = isSelected ? UiBrushes.AccentBorderLight : UiBrushes.DarkSlateBorder,
                BorderThickness = new Thickness(isSelected ? 2.2 : 1.4),
                Padding = new Thickness(12, 6, 12, 6),
                Cursor = Cursors.Hand,
                ToolTip = "点击配置 PLC 基础参数与 8 大工业通讯协议"
            };
            Panel.SetZIndex(bd, 5);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = new Border
            {
                Background = UiBrushes.Accent,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 3, 7, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = "PLC", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 11.5 }
            };
            Grid.SetColumn(badge, 0);

            string cpuShort = (plc.CpuModel ?? "CPU 1214C").Split('(')[0].Trim();
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = plc.ProjectName,
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12.6,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{cpuShort} · {plc.TargetTiaVersion} · DB{TiaFolderLayout.CentralDbNumber(plc)}",
                Foreground = UiBrushes.AccentLightText,
                FontSize = 10.6,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(sp, 1);

            grid.Children.Add(badge);
            grid.Children.Add(sp);
            bd.Child = grid;
            bd.MouseLeftButtonUp += (s, e) => onClick?.Invoke();
            return bd;
        }

        private static FrameworkElement BuildStationCard(
            PlcProjectConfig plc,
            SubDeviceConfig st,
            double w,
            double h,
            bool isExactSelected,
            bool isInPath,
            Action<SubDeviceConfig> onSelectStation,
            Action<SubDeviceConfig> onQuickAddDevice)
        {
            var bd = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(8),
                Background = isExactSelected ? UiBrushes.AccentSoft : Brushes.White,
                BorderBrush = isExactSelected ? UiBrushes.Accent : (isInPath ? UiBrushes.AccentBorderMid : UiBrushes.BorderInput),
                BorderThickness = new Thickness(isExactSelected ? 2 : 1.3),
                Padding = new Thickness(10, 5, 8, 5),
                Cursor = Cursors.Hand
            };
            Panel.SetZIndex(bd, 5);

            var dp = new DockPanel();
            var addBtn = new Button
            {
                Content = "+",
                Width = 22,
                Height = 22,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = UiBrushes.Accent,
                Background = UiBrushes.AccentSoft,
                BorderBrush = UiBrushes.AccentBorderMid,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"在 [{st.Name}] 下快速新增设备"
            };
            addBtn.Click += (s, e) =>
            {
                e.Handled = true;
                onQuickAddDevice?.Invoke(st);
            };
            DockPanel.SetDock(addBtn, Dock.Right);

            int hmiNum = TiaFolderLayout.HmiDbNumber(plc, st);
            string stLangTag = TiaFolderLayout.ResolveStationDevicesUseLad(plc, st) ? "LAD" : "SCL";
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            sp.Children.Add(new TextBlock
            {
                Text = st.Name,
                FontWeight = FontWeights.Bold,
                FontSize = 12.2,
                Foreground = UiBrushes.TextDark,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{TiaFolderLayout.IoDbName(st)} · DB{hmiNum} · {st.Actuators.Count}台 · {stLangTag}",
                Foreground = UiBrushes.GreenText,
                FontFamily = UiBrushes.MonoFont,
                FontSize = 10.2,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            dp.Children.Add(addBtn);
            dp.Children.Add(sp);
            bd.Child = dp;
            bd.MouseLeftButtonUp += (s, e) => onSelectStation?.Invoke(st);
            return bd;
        }

        private static FrameworkElement BuildActuatorCard(
            PlcProjectConfig plc,
            SubDeviceConfig st,
            ActuatorConfig act,
            IDictionary<string, ActuatorTemplate> dict,
            double w,
            double h,
            bool isSelected,
            Action<SubDeviceConfig, ActuatorConfig> onSelectActuator)
        {
            ActuatorTemplate tpl = null;
            if (!string.IsNullOrEmpty(act.TemplateId))
                dict.TryGetValue(act.TemplateId, out tpl);

            SolidColorBrush dotBrush = UiBrushes.LineNormal;
            string shortType = "未绑定";
            if (tpl != null)
            {
                shortType = tpl.FbName.Replace("FB_", "");
                if (tpl.Category.Contains("电机")) dotBrush = UiBrushes.PurpleDot;
                else if (tpl.Category.Contains("气")) dotBrush = UiBrushes.GreenSuccess;
                else if (tpl.Category.Contains("阀") || tpl.Category.Contains("过程")) dotBrush = UiBrushes.BlueDot;
                else if (tpl.Category.Contains("安全")) dotBrush = UiBrushes.RedDot;
                else dotBrush = UiBrushes.AmberDot;
            }

            int ptCount = act.DiPoints.Count + act.DoPoints.Count + act.AiPoints.Count + act.AoPoints.Count;
            bool isLad = TiaFolderLayout.ResolveActuatorEffectiveLanguage(plc, act) == BlockLanguageMode.Lad;
            string langBadge = isLad ? "LAD" : "SCL";

            var bd = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(7),
                Background = isSelected ? UiBrushes.AccentSoft : Brushes.White,
                BorderBrush = isSelected ? UiBrushes.Accent : UiBrushes.BorderLight,
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Padding = new Thickness(9, 5, 9, 5),
                Cursor = Cursors.Hand
            };
            Panel.SetZIndex(bd, 5);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new DockPanel();
            var langPill = new Border
            {
                Background = isLad ? UiBrushes.AmberSoft : UiBrushes.SurfaceMuted,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = langBadge,
                    FontSize = 9.2,
                    FontWeight = FontWeights.Bold,
                    FontFamily = UiBrushes.MonoFont,
                    Foreground = isLad ? UiBrushes.AmberText : UiBrushes.TextMuted
                }
            };
            DockPanel.SetDock(langPill, Dock.Right);
            titleRow.Children.Add(langPill);

            var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftTitle.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = dotBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });
            leftTitle.Children.Add(new TextBlock
            {
                Text = act.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.6,
                Foreground = UiBrushes.TextDark,
                MaxWidth = w - 58,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            titleRow.Children.Add(leftTitle);

            sp.Children.Add(titleRow);
            sp.Children.Add(new TextBlock
            {
                Text = $"{shortType} · {ptCount}信号",
                FontSize = 10.2,
                Foreground = isSelected ? UiBrushes.Accent : UiBrushes.TextMuted,
                Margin = new Thickness(12, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            bd.Child = sp;
            bd.MouseLeftButtonUp += (s, e) => onSelectActuator?.Invoke(st, act);
            return bd;
        }
    }
}

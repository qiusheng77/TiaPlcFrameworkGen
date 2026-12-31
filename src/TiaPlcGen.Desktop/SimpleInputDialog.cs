using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TiaPlcGen.Desktop
{
    /// <summary>
    /// 轻量级文本输入对话框（用于模板库新增分层 / 重命名分层等操作）
    /// </summary>
    public static class SimpleInputDialog
    {
        public static string Show(Window owner, string title, string prompt, string defaultText = "")
        {
            string result = null;
            var win = new Window
            {
                Title = title,
                Width = 420,
                Height = 185,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize,
                Background = Brushes.White,
                FontFamily = new FontFamily("Microsoft YaHei UI")
            };

            var root = new Grid { Margin = new Thickness(18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lbl = new TextBlock
            {
                Text = prompt,
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85))
            };
            Grid.SetRow(lbl, 0);
            root.Children.Add(lbl);

            var tb = new TextBox
            {
                Text = defaultText ?? string.Empty,
                Height = 34,
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 13,
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(1)
            };
            Grid.SetRow(tb, 2);
            root.Children.Add(tb);

            var btnPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var btnCancel = new Button
            {
                Content = "取消",
                Width = 78,
                Height = 32,
                Margin = new Thickness(0, 0, 8, 0),
                IsCancel = true
            };
            var btnOk = new Button
            {
                Content = "确定",
                Width = 78,
                Height = 32,
                IsDefault = true,
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            btnOk.Click += (s, e) =>
            {
                result = tb.Text.Trim();
                win.DialogResult = true;
            };
            btnPanel.Children.Add(btnCancel);
            btnPanel.Children.Add(btnOk);
            Grid.SetRow(btnPanel, 4);
            root.Children.Add(btnPanel);

            win.Content = root;
            win.Loaded += (s, e) => { tb.Focus(); tb.SelectAll(); };
            return win.ShowDialog() == true ? result : null;
        }
    }
}

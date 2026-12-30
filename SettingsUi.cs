using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LiteBar
{
    /// <summary>Seadete aken ehitatakse automaatselt UiSettings klassi [Setting] atribuutidest.</summary>
    internal class SettingsUi
    {
        public Window Win;

        public SettingsUi()
        {
            Win = new Window();
            Win.Title = Lang.T("LiteBar settings", "LiteBar seaded", "Настройки LiteBar");
            Win.Width = 560;
            Win.Height = 660;
            Win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Win.Resources.MergedDictionaries.Add((ResourceDictionary)XamlLoader.Load("Settings.xaml"));
            Win.Background = new SolidColorBrush(Color.FromRgb(0x14, 0x18, 0x1F));
            Win.Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xF8));

            UiSettings ui = ConfigStore.Current.Ui;
            List<PropertyInfo> props = typeof(UiSettings).GetProperties()
                .Where(delegate(PropertyInfo p) { return Attribute.GetCustomAttribute(p, typeof(SettingAttribute)) != null; })
                .OrderBy(delegate(PropertyInfo p) { return p.MetadataToken; })
                .ToList();

            TabControl tabs = new TabControl();
            tabs.Margin = new Thickness(10, 10, 10, 0);

            List<string> groups = new List<string>();
            foreach (PropertyInfo p in props)
            {
                string g = ((SettingAttribute)Attribute.GetCustomAttribute(p, typeof(SettingAttribute))).Group;
                if (!groups.Contains(g)) groups.Add(g);
            }
            foreach (string group in groups)
            {
                StackPanel stack = new StackPanel();
                stack.Margin = new Thickness(14, 10, 14, 10);
                foreach (PropertyInfo p in props)
                {
                    SettingAttribute a = (SettingAttribute)Attribute.GetCustomAttribute(p, typeof(SettingAttribute));
                    if (a.Group == group) stack.Children.Add(MakeRow(ui, p, a));
                }
                ScrollViewer sv = new ScrollViewer();
                sv.Content = stack;
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                TabItem ti = new TabItem();
                ti.Header = Lang.Pair(group);
                ti.Content = sv;
                tabs.Items.Add(ti);
            }

            Button addApp = new Button();
            addApp.Content = Lang.T("Add app to dock…", "Lisa rakendus dokki…", "Добавить приложение в док…");
            addApp.Padding = new Thickness(12, 5, 12, 5);
            addApp.Margin = new Thickness(0, 0, 8, 0);
            addApp.Click += delegate
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Filter = Lang.T("Apps", "Rakendused", "Приложения") + "|*.exe;*.lnk";
                if (dlg.ShowDialog() == true) Shell.PinToDock(dlg.FileName);
            };

            Button reset = new Button();
            reset.Content = Lang.T("Reset to defaults", "Lähtesta vaikeseaded", "Сбросить настройки");
            reset.Padding = new Thickness(12, 5, 12, 5);
            reset.Margin = new Thickness(0, 0, 8, 0);
            reset.Click += delegate
            {
                if (MessageBox.Show(Lang.T("Reset all settings to their default values?", "Lähtesta kõik välimuse seaded vaikeväärtustele?", "Сбросить все настройки оформления по умолчанию?"), "LiteBar",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                ConfigStore.ResetUi();
                ConfigStore.Save();
                Shell.ApplyAll();
                Win.Close();
                Shell.OpenSettings();
            };

            Button save = new Button();
            save.Content = Lang.T("Save and close", "Salvesta ja sulge", "Сохранить и закрыть");
            save.Padding = new Thickness(14, 5, 14, 5);
            save.IsDefault = true;
            save.Click += delegate { Win.Close(); };

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(10);
            buttons.Children.Add(addApp);
            buttons.Children.Add(reset);
            buttons.Children.Add(save);

            DockPanel root = new DockPanel();
            DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(tabs);
            Win.Content = root;

            Win.Closing += delegate { ConfigStore.Save(); };
        }

        static Grid NewRow(string label)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 5, 0, 5);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock t = new TextBlock();
            t.Text = label;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(t);
            return g;
        }

        static void Put(Grid g, UIElement el, int col)
        {
            Grid.SetColumn(el, col);
            g.Children.Add(el);
        }

        static bool ValidColor(string s)
        {
            try { ColorConverter.ConvertFromString(s); return true; } catch { return false; }
        }

        static int Clamp(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }

        static UIElement MakeRow(UiSettings ui, PropertyInfo p, SettingAttribute a)
        {
            // --- märkeruut ---
            if (p.PropertyType == typeof(bool))
            {
                CheckBox cb = new CheckBox();
                cb.Content = Lang.Pair(a.Label);
                cb.IsChecked = (bool)p.GetValue(ui, null);
                cb.Margin = new Thickness(0, 6, 0, 6);
                cb.Click += delegate { p.SetValue(ui, cb.IsChecked == true, null); Shell.RequestApply(); };
                return cb;
            }

            Grid row = NewRow(Lang.Pair(a.Label));

            // --- number (slider + täpne sisestus) ---
            if (p.PropertyType == typeof(int))
            {
                int min = (int)a.Min, max = (int)a.Max;
                int cur = Clamp((int)p.GetValue(ui, null), min, max);
                Slider slider = new Slider();
                slider.Minimum = min; slider.Maximum = max; slider.Value = cur;
                slider.IsSnapToTickEnabled = true; slider.TickFrequency = 1;
                slider.VerticalAlignment = VerticalAlignment.Center;
                TextBox box = new TextBox();
                box.Text = cur.ToString();
                box.Width = 46;
                box.Margin = new Thickness(8, 0, 0, 0);
                box.Padding = new Thickness(3);
                box.TextAlignment = TextAlignment.Center;
                slider.ValueChanged += delegate(object s, RoutedPropertyChangedEventArgs<double> e)
                {
                    int v = (int)e.NewValue;
                    p.SetValue(ui, v, null);
                    box.Text = v.ToString();
                    Shell.RequestApply();
                };
                box.LostFocus += delegate
                {
                    int v;
                    if (int.TryParse(box.Text, out v)) slider.Value = Clamp(v, min, max);
                    else box.Text = ((int)slider.Value).ToString();
                };
                Put(row, slider, 1);
                Put(row, box, 2);
                return row;
            }

            // --- valik (nupurida) ---
            if (a.Options != null)
            {
                WrapPanel panel = new WrapPanel();
                panel.VerticalAlignment = VerticalAlignment.Center;
                string[] labels = a.Labels ?? a.Options;
                int curIdx = Array.IndexOf(a.Options, (string)p.GetValue(ui, null));
                if (curIdx < 0) curIdx = 0;
                for (int k = 0; k < labels.Length; k++)
                {
                    int idx = k;
                    RadioButton rb = new RadioButton();
                    rb.Content = Lang.Pair(labels[k]);
                    rb.GroupName = p.Name;
                    rb.SetResourceReference(FrameworkElement.StyleProperty, "OptBtn");
                    rb.IsChecked = (k == curIdx);
                    rb.Checked += delegate
                    {
                        p.SetValue(ui, a.Options[idx], null);
                        if (p.Name == "Language")
                        {
                            // Keel rakendub taaskäivitusega, nii on kõik aknad kohe õiges keeles
                            if (a.Options[idx] != Lang.Code) { ConfigStore.Save(); Program.Restart(); }
                            return;
                        }
                        Shell.RequestApply();
                    };
                    panel.Children.Add(rb);
                }
                Grid.SetColumnSpan(panel, 2);
                Put(row, panel, 1);
                return row;
            }

            string current = (string)p.GetValue(ui, null) ?? "";

            // --- värv (hex + eelvaade) ---
            if (a.Color)
            {
                TextBox box = new TextBox();
                box.Text = current;
                box.VerticalAlignment = VerticalAlignment.Center;
                box.Padding = new Thickness(3);
                Border swatch = new Border();
                swatch.Width = 26; swatch.Height = 22;
                swatch.Margin = new Thickness(8, 0, 0, 0);
                swatch.CornerRadius = new CornerRadius(5);
                swatch.BorderBrush = Brushes.Gray;
                swatch.BorderThickness = new Thickness(1);
                swatch.Background = Shell.MakeBrush(current, "#00000000");
                box.TextChanged += delegate
                {
                    if (!ValidColor(box.Text)) return;
                    p.SetValue(ui, box.Text, null);
                    swatch.Background = Shell.MakeBrush(box.Text, "#00000000");
                    Shell.RequestApply();
                };
                Put(row, box, 1);
                Put(row, swatch, 2);
                return row;
            }

            // --- faili valik ---
            if (a.File)
            {
                TextBox box = new TextBox();
                box.Text = current;
                box.VerticalAlignment = VerticalAlignment.Center;
                box.Padding = new Thickness(3);
                Button browse = new Button();
                browse.Content = "…";
                browse.Width = 28;
                browse.Margin = new Thickness(8, 0, 0, 0);
                box.TextChanged += delegate { p.SetValue(ui, box.Text.Trim(), null); Shell.RequestApply(); };
                browse.Click += delegate
                {
                    OpenFileDialog dlg = new OpenFileDialog();
                    dlg.Filter = "Pildid|*.png;*.ico;*.jpg;*.jpeg;*.bmp";
                    if (dlg.ShowDialog() == true) box.Text = dlg.FileName;
                };
                Put(row, box, 1);
                Put(row, browse, 2);
                return row;
            }

            // --- tavaline tekst ---
            TextBox text = new TextBox();
            text.Text = current;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Padding = new Thickness(3);
            text.TextChanged += delegate { p.SetValue(ui, text.Text, null); Shell.RequestApply(); };
            Grid.SetColumnSpan(text, 2);
            Put(row, text, 1);
            return row;
        }
    }
}

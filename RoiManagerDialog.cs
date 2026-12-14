using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using VisionInspection.Detection;
using VisionInspection.Models;

namespace VisionInspection;

/// <summary>
/// 检测项管理弹窗（表格化）：一行一个检测项，名称/启用/判断/阈值/存图/总范围直接在单元格编辑，
/// 几何列只读（几何编辑在主图像叠加层：选中→拖拽/缩放/旋转，右键删除，「重绘选中项」重画）。
/// </summary>
public sealed class RoiManagerDialog : Window
{
	public sealed class RoiRow : INotifyPropertyChanged
	{
		public int Index { get; init; }
		public string No { get; init; } = "";
		public string Geometry { get; init; } = "";

		private string _name = "";
		public string Name { get => _name; set => Set(ref _name, value); }

		private bool _enabled;
		public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

		private int _judgeIndex;
		public int JudgeIndex { get => _judgeIndex; set => Set(ref _judgeIndex, value); }

		private string _threshold = "";
		public string Threshold { get => _threshold; set => Set(ref _threshold, value); }

		private bool _saveImage;
		public bool SaveImage { get => _saveImage; set => Set(ref _saveImage, value); }

		private string _target = "";
		public string Target { get => _target; set => Set(ref _target, value); }

		private bool _scope;
		public bool Scope { get => _scope; set => Set(ref _scope, value); }

		public event PropertyChangedEventHandler? PropertyChanged;

		private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
		{
			if (!EqualityComparer<T>.Default.Equals(field, value))
			{
				field = value;
				PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name!));
			}
		}
	}

	private readonly MainWindow _main;
	private readonly RecipeNode _hostNode;
	private readonly NodeParamDialog? _hostDialog;
	private readonly DataGrid _grid;
	private readonly TextBlock _hint;
	private bool _loading;
	private bool _reverting;

	public RoiManagerDialog(MainWindow main, RecipeNode hostNode, NodeParamDialog? hostDialog)
	{
		_main = main;
		_hostNode = hostNode;
		_hostDialog = hostDialog;

		Title = $"检测项管理 — {hostNode.Name}";
		Width = 840;
		Height = 520;
		MinWidth = 680;
		MinHeight = 380;
		ShowInTaskbar = false;
		Owner = (Window?)hostDialog ?? main;
		WindowStartupLocation = WindowStartupLocation.CenterOwner;
		Background = (Brush)Application.Current.Resources["BgBrush"];

		var root = new Grid();
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		var headerBar = new Border
		{
			Style = (Style)Application.Current.Resources["DialogHeaderBar"]
		};
		var headerDock = new DockPanel();
		var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		buttons.Children.Add(new Button
		{
			Content = "新建检测项",
			Margin = new Thickness(0, 0, 6, 0),
		}.Apply(b => b.Click += (_, _) => { AddNew(); ScheduleRefresh(); }));
		buttons.Children.Add(new Button
		{
			Content = "重绘选中项",
			Margin = new Thickness(0, 0, 6, 0),
			ToolTip = "进入绘制模式：在主图像区画一个新框，替换选中检测项的位置（名称与参数保留）",
		}.Apply(b => b.Click += (_, _) => { RedrawSelected(); }));
		buttons.Children.Add(new Button
		{
			Content = "删除",
		}.Apply(b => b.Click += (_, _) => { DeleteSelected(); ScheduleRefresh(); }));
		DockPanel.SetDock(buttons, Dock.Right);
		headerDock.Children.Add(buttons);

		var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		titles.Children.Add(new TextBlock
		{
			Text = $"检测项管理 · {hostNode.Name}",
			FontWeight = FontWeights.SemiBold,
			FontSize = 14
		});
		titles.Children.Add(new TextBlock
		{
			Text = "每行对应独立检测区域；表格内修改即时回写方案",
			FontSize = 11.5,
			Foreground = (Brush)Application.Current.Resources["MutedTextBrush"],
			Margin = new Thickness(0, 2, 0, 0)
		});
		headerDock.Children.Add(titles);
		headerBar.Child = headerDock;
		root.Children.Add(headerBar);

		_grid = BuildGrid();
		_grid.SelectionChanged += (_, _) =>
		{
			_main.SetManagerHighlight(_hostNode, _grid.SelectedIndex);
		};
		var tableCard = new Border
		{
			Style = (Style)Application.Current.Resources["Card"],
			Margin = new Thickness(12, 10, 12, 10),
			Child = _grid
		};
		Grid.SetRow(tableCard, 1);
		root.Children.Add(tableCard);

		var footerBar = new Border
		{
			Style = (Style)Application.Current.Resources["DialogFooterBar"]
		};
		_hint = new TextBlock
		{
			Text = _hostNode.Type == "CharRec"
				? "提示：可直接修改名称、启用、判断、阈值、存图及目标字符（留空只按置信度判定）；勾选「总范围」可限定其余检测项的有效字符区域。"
				: "提示：可直接修改名称、启用、判断、阈值与存图；勾选「总范围」可限定其余检测项的有效区域。主视口点选 ROI 可移动/缩放/旋转，右键删除。",
			TextWrapping = TextWrapping.Wrap,
			Foreground = (Brush)Application.Current.Resources["MutedTextBrush"],
			FontSize = 11.5,
		};
		footerBar.Child = _hint;
		Grid.SetRow(footerBar, 2);
		root.Children.Add(footerBar);

		Content = root;
		RefreshData();
		Activated += (_, _) => RefreshData();
	}

	private List<RoiItem> OwnItemsFull =>
		NodeRois.ParseOwnFull(_hostNode.Params.GetValueOrDefault("own_rois"));

	private DataGrid BuildGrid()
	{
		var grid = new DataGrid
		{
			AutoGenerateColumns = false,
			CanUserAddRows = false,
			CanUserDeleteRows = false,
			CanUserReorderColumns = false,
			CanUserResizeRows = false,
			HeadersVisibility = DataGridHeadersVisibility.Column,
			SelectionMode = DataGridSelectionMode.Single,
			SelectionUnit = DataGridSelectionUnit.FullRow,
			BorderThickness = new Thickness(0),
			MinRowHeight = 32,
		};

		grid.Columns.Add(new DataGridTextColumn
		{
			Header = "#",
			Binding = new Binding(nameof(RoiRow.No)),
			IsReadOnly = true,
			Width = new DataGridLength(44),
		});
		grid.Columns.Add(TextColumn("名称", nameof(RoiRow.Name), 118));
		grid.Columns.Add(new DataGridTextColumn
		{
			Header = "几何 (cx, cy, w, h, 角度)",
			Binding = new Binding(nameof(RoiRow.Geometry)),
			IsReadOnly = true,
			Width = new DataGridLength(1, DataGridLengthUnitType.Star),
			MinWidth = 186
		});
		grid.Columns.Add(CheckColumn("启用", 54, nameof(RoiRow.Enabled)));

		var judgeCol = new DataGridTemplateColumn { Header = "判断模式", Width = new DataGridLength(112) };
		var judgeFactory = new FrameworkElementFactory(typeof(ComboBox));
		judgeFactory.SetValue(ComboBox.ItemsSourceProperty, new[] { "参与判定", "仅观察" });
		judgeFactory.SetValue(ComboBox.MinHeightProperty, 24.0);
		judgeFactory.SetValue(ComboBox.HeightProperty, 24.0);
		judgeFactory.SetBinding(Selector.SelectedIndexProperty, new Binding(nameof(RoiRow.JudgeIndex)) { Mode = BindingMode.TwoWay });
		judgeFactory.AddHandler(ComboBox.SelectionChangedEvent, (SelectionChangedEventHandler)((s, _) =>
		{
			if (_loading || _reverting || s is not ComboBox cb || cb.DataContext is not RoiRow row) return;
			var idx = cb.SelectedIndex;
			if (idx >= 0 && idx != row.JudgeIndex)
			{
				row.JudgeIndex = idx;
			}
		}));
		judgeCol.CellTemplate = new DataTemplate { VisualTree = judgeFactory };
		grid.Columns.Add(judgeCol);

		grid.Columns.Add(TextColumn("阈值", nameof(RoiRow.Threshold), 72));
		grid.Columns.Add(CheckColumn("存图", 54, nameof(RoiRow.SaveImage)));
		if (_hostNode.Type == "CharRec")
		{
			grid.Columns.Add(TextColumn("目标字符", nameof(RoiRow.Target), 92));
		}
		grid.Columns.Add(CheckColumn("总范围", 64, nameof(RoiRow.Scope)));
		return grid;
	}

	private DataGridTemplateColumn CheckColumn(string header, double width, string propertyPath)
	{
		var col = new DataGridTemplateColumn { Header = header, Width = new DataGridLength(width) };
		var factory = new FrameworkElementFactory(typeof(CheckBox));
		factory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
		factory.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
		factory.SetValue(FocusableProperty, false);
		factory.SetBinding(ToggleButton.IsCheckedProperty, new Binding(propertyPath)
		{
			Mode = BindingMode.TwoWay,
			UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
		});
		col.CellTemplate = new DataTemplate { VisualTree = factory };
		return col;
	}

	private DataGridTemplateColumn TextColumn(string header, string propertyPath, double width)
	{
		var col = new DataGridTemplateColumn { Header = header, Width = new DataGridLength(width) };
		var factory = new FrameworkElementFactory(typeof(TextBox));
		factory.SetBinding(TextBox.TextProperty, new Binding(propertyPath)
		{
			Mode = BindingMode.TwoWay,
			UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
		});
		factory.SetValue(TextBox.MinHeightProperty, 24.0);
		factory.SetValue(TextBox.HeightProperty, 24.0);
		factory.SetValue(TextBox.PaddingProperty, new Thickness(6, 2, 6, 2));
		factory.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
		col.CellTemplate = new DataTemplate { VisualTree = factory };
		return col;
	}

	private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (_loading || _reverting || sender is not RoiRow row) return;
		switch (e.PropertyName)
		{
			case nameof(RoiRow.Name):
				HandleRename(row);
				break;
			case nameof(RoiRow.Threshold):
				if (row.Threshold.Trim().Length > 0 && !double.TryParse(row.Threshold.Trim(), out _))
				{
					AppendHint($"阈值「{row.Threshold.Trim()}」不是有效数值，已恢复原值");
					RevertThreshold(row);
				}
				else
				{
					WriteMeta(row);
				}
				break;
			case nameof(RoiRow.Enabled):
			case nameof(RoiRow.SaveImage):
			case nameof(RoiRow.JudgeIndex):
			case nameof(RoiRow.Target):
				WriteMeta(row);
				break;
			case nameof(RoiRow.Scope):
				if (row.Scope)
				{
					_main.SetScopeIndex(_hostNode, row.Index);
					ScheduleRefresh();
				}
				else if (_main.GetScopeIndex(_hostNode) == row.Index)
				{
					_main.SetScopeIndex(_hostNode, -1);
				}
				break;
		}
	}

	private void HandleRename(RoiRow row)
	{
		var name = row.Name.Trim();
		if (name.Length == 0)
		{
			AppendHint("检测项名称不能为空，已恢复原值");
			RevertName(row);
			return;
		}
		_main.RenameOwnRoi(_hostNode, row.Index, name);
		ScheduleRefresh();
	}

	private void WriteMeta(RoiRow row)
	{
		_main.SetRoiMeta(_hostNode, row.Index, new RoiMeta(
			Enabled: row.Enabled,
			Judge: row.JudgeIndex == 1 ? "仅观察" : "",
			Threshold: row.Threshold.Trim(),
			SaveImage: row.SaveImage,
			Target: row.Target.Trim()));
	}

	private void RevertName(RoiRow row)
	{
		var items = OwnItemsFull;
		var old = row.Index >= 0 && row.Index < items.Count ? items[row.Index].Name : row.Name;
		_reverting = true;
		try { row.Name = old; }
		finally { _reverting = false; }
	}

	private void RevertThreshold(RoiRow row)
	{
		var items = OwnItemsFull;
		var old = row.Index >= 0 && row.Index < items.Count ? items[row.Index].Meta.Threshold : row.Threshold;
		_reverting = true;
		try { row.Threshold = old; }
		finally { _reverting = false; }
	}

	private void ScheduleRefresh() =>
		Dispatcher.BeginInvoke(RefreshData, System.Windows.Threading.DispatcherPriority.Background);

	private void RefreshData()
	{
		if (_loading) return;
		var selected = _grid.SelectedIndex;
		_loading = true;
		try
		{
			var items = OwnItemsFull;
			var scope = _main.GetScopeIndex(_hostNode);
			var rows = new List<RoiRow>(items.Count);
			for (var i = 0; i < items.Count; i++)
			{
				var it = items[i];
				var row = new RoiRow
				{
					Index = i,
					No = $"{i + 1:D2}",
					Name = it.Name,
					Geometry = it.Rect.Serialize(),
					Enabled = it.Meta.Enabled,
					JudgeIndex = string.Equals(it.Meta.Judge, "仅观察", StringComparison.Ordinal) ? 1 : 0,
					Threshold = it.Meta.Threshold,
					SaveImage = it.Meta.SaveImage,
					Target = it.Meta.Target,
					Scope = scope == i,
				};
				row.PropertyChanged += Row_PropertyChanged;
				rows.Add(row);
			}
			_grid.ItemsSource = rows;
			_grid.SelectedIndex = selected >= 0 && selected < items.Count ? selected : -1;
		}
		finally
		{
			_loading = false;
		}
	}

	private void AddNew() => _main.AddOwnRoi(_hostNode);

	private void RedrawSelected()
	{
		var index = _grid.SelectedIndex;
		var own = OwnItemsFull;
		if (index < 0 || index >= own.Count)
		{
			AppendHint("请先在表格中选择要重绘的检测项");
			return;
		}
		_main.StartRoiRedraw(_hostNode, index, _hostDialog);
		AppendHint($"重绘模式已开启：请在主图像区拖拽新框替换「{own[index].Name}」的几何位置");
	}

	private void DeleteSelected()
	{
		var index = _grid.SelectedIndex;
		var own = OwnItemsFull;
		if (index < 0 || index >= own.Count)
		{
			AppendHint("请先在表格中选择要删除的检测项");
			return;
		}
		_main.DeleteOwnRoi(_hostNode, index);
	}

	private void AppendHint(string text) => _hint.Text = text;

	internal void SelectRoiIndex(int index)
	{
		if (index < 0 || index >= _grid.Items.Count || _grid.SelectedIndex == index) return;
		_grid.SelectedIndex = index;
		if (_grid.SelectedItem is { } item) _grid.ScrollIntoView(item);
	}

	internal void RefreshExternal() => RefreshData();
}

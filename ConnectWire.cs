using Eto.Drawing;
using Eto.Forms;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Rhino.UI;

using System;
using System.Collections.Generic;
using System.Linq;

namespace WireTools
{
    class ConnectWireForm : Form
    {
        readonly DrawArea _drawArea;
        readonly FilterCollection<ComponentData> _candidateRows = new();
        readonly FilterCollection<ComponentData> _inputRows = new();
        readonly FilterCollection<ComponentData> _outputRows = new();
        readonly GridView _candidateGridView;
        readonly GridView _leftGridView;
        readonly GridView _rightGridView;
        enum ParamTableNames { Left, Right };
        readonly SearchBox _searchBox;
        GH_Document _ghDocument;
        readonly GH_NamedView _ghNamedView = new();
        readonly int _namedViewLength = 200;
        readonly float _zoomFactor = 2;
        readonly Label _statusLabel;
        const string Bell = "🔔";
        string _previousStatusMessage = Bell;
        readonly UITimer _statusMessageTimer = new();


        /// <summary>
        /// Initializes a new instance of the ConnectWireForm class.
        /// </summary>
        internal ConnectWireForm()
        {
            var editor = Instances.EtoDocumentEditor;
            
            // Container
            var layout = new DynamicLayout
            {
                Padding = new Padding(5),
                Spacing = new Size(5, 10),
            };

            // Controls
            _searchBox = CreateSearchBox();
            _candidateGridView = CreateCandidateGridView();
            _leftGridView = CreateLeftGridView();
            _rightGridView = CreateRightGridView();
            var addButtons = CreateAddButtons();

            // Search FilterCollection
            _candidateRows.Filter = SearchTextFilter;

            // Row 1: SearchBox 
            layout.AddCentered(_searchBox);

            // Row 2: Candidate List
            layout.AddCentered(_candidateGridView, xscale: true);

            // Row 3: Add Buttons
            layout.AddSeparateRow(null, null, false, false, addButtons);

            // Row 4: Output Param List and Input Param List
            layout.BeginVertical(yscale: true);
            layout.BeginHorizontal();
            layout.Add(_leftGridView, xscale: true, yscale: true);
            layout.Add(new Panel() { Width = 5 }, xscale: false, yscale: true); // Spacer
            layout.Add(_rightGridView, xscale: true, yscale: true);
            layout.EndHorizontal();
            layout.EndVertical();

            // Row 4: Buttons
            layout.AddSeparateRow(null, null, false, false, WireButtons());

            // Row 5: Status Bar
            _statusLabel = new Label() { Text = "🔔" };
            _statusLabel.MouseDown += (s, e) => ShowStatusMessage(_previousStatusMessage);
            layout.AddSeparateRow(null, _statusLabel);


            // Form
            Title = "Connect Wire";
            ShowInTaskbar = false;
            Padding = new Padding(5);
            Owner = editor ?? throw new InvalidOperationException("Grasshopper not found.");
            Content = layout;
            Icon = WireTools.Properties.Resources.AppIcon.ToEto();
            this.UseRhinoStyle();
            this.Show();

            // Set external events
            Instances.DocumentEditor.VisibleChanged += OnVisibleChanged;

            // DrawArea
            _drawArea = new DrawArea() { Owner = this };
            _drawArea.Show();
        }

        #region Show Status Message
        void ShowStatusMessage(string message, double second = 3.0)
        {
            _statusLabel.Text = _previousStatusMessage = message;

            _statusMessageTimer?.Stop();
            _statusMessageTimer.Interval = second;
            _statusMessageTimer.Elapsed += (s, e) =>
            {
                _statusLabel.Text = Bell;
                _statusMessageTimer.Stop();
            };
            _statusMessageTimer.Start();
        }
        #endregion

        #region SearchBox
        SearchBox CreateSearchBox()
        {
            var searchBox = new SearchBox
            {
                Width = 300,
                PlaceholderText = "Type Name, Nickname or Group Name..."
            };
            searchBox.TextChanging += OnSearchTextChanging;
            searchBox.TextChanged += OnSearchTextChanged;
            searchBox.GotFocus += (s, e) =>
            {
                var button = this.FindChild<ToggleButton>();
                button.Checked = false;
            };
            return searchBox;
        }

        void OnSearchTextChanging(object sender, TextChangingEventArgs e)
        {
            if (string.IsNullOrEmpty(e.OldText) && !string.IsNullOrEmpty(e.NewText))
            {
                CreateCurrentView();
            }
        }

        void RefreshComponentData()
        {
            TryUpdateGhDocument();
            GhGroupData.Update();
            using (_candidateGridView.SelectionPreserver)
                TryBuildRows();
            using (_leftGridView.SelectionPreserver)
                TryRebuildRows(_outputRows);
            using (_rightGridView.SelectionPreserver)
                TryRebuildRows(_inputRows);
        }
        void RefreshLeftRightComponentData()
        {
            TryUpdateGhDocument();
            GhGroupData.Update();
            using (_leftGridView.SelectionPreserver)
                TryRebuildRows(_outputRows);
            using (_rightGridView.SelectionPreserver)
                TryRebuildRows(_inputRows);
        }

        bool TryUpdateGhDocument()
        {
            _ghDocument = Instances.ActiveCanvas?.Document;
            return _ghDocument is not null;
        }

        bool TryBuildRows()
        {
            if (_ghDocument == null) return false;

            var objects = _ghDocument.Objects;
            var filtered = objects.Where(obj => obj is IGH_Component or IGH_Param);

            _candidateRows.Clear();

            foreach (var obj in filtered)
            {
                _candidateRows.Add(new ComponentData(obj));
            }

            _candidateRows.Refresh();  // This refresh method is required after the canvas changes.

            return true;
        }

        bool TryRebuildRows(FilterCollection<ComponentData> collection)
        {
            if (collection.Count == 0) return false;

            var items = collection
                .Where(item => _ghDocument?.FindParameter(item.InstanceGuid) is not null)
                .Select(item => _ghDocument.FindObject(item.InstanceGuid, false))
                .ToArray();

            collection.Clear();

            foreach (var item in items)
            {
                collection.Add(new ComponentData(item));
            }

            collection.Refresh();

            return true;
        }

        void CreateCurrentView()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                _ghNamedView.Zoom = _zoomFactor;
                _ghNamedView.LoadFromViewport(canvas.Viewport, GH_NamedViewType.center);
                ShowStatusMessage("Save the current view to return to it later...");
            }
        }

        void OnSearchTextChanged(object sender, EventArgs e) => Search();

        void Search()
        {
            if (string.IsNullOrEmpty(_searchBox.Text))
            {
                _candidateGridView.Visible = false;
                _candidateGridView.UnselectAll();
                return;
            }

            _candidateRows.Refresh();

            if (_candidateRows.Count > 0)
            {
                _candidateGridView.Height = ChangeGridHeight(_candidateRows.Count);
                _candidateGridView.Visible = true;
            }
            else
            {
                _candidateGridView.Visible = false;
            }
        }

        static int ChangeGridHeight(int rowCount)
        {
            int maxRowsToShow = 5; // Cap the display so it acts like a dropdown overlay
            int rowsToCalculate = Math.Min(rowCount, maxRowsToShow);

            int rowHeight = 25; // Eto rows are roughly 22-26 pixels tall
            int headerHeight = 28; // Approximate height for the column headers
            int paddingSafety = 4; // Top/bottom border padding thickness

            return (rowsToCalculate * rowHeight) + headerHeight + paddingSafety;
        }

        bool SearchTextFilter(ComponentData data)
        {
            var text = _searchBox.Text;

            if (string.IsNullOrEmpty(text)) return false;

            return
                data.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                data.NickName.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                data.Groups.Contains(text, StringComparison.OrdinalIgnoreCase);
        }
        #endregion

        #region Candidate GridView
        GridView CreateCandidateGridView()
        {
            var gridView = new GridView
            {
                ID = "CandidateGridView",
                ShowHeader = true,
                AllowMultipleSelection = true,
                DataStore = _candidateRows,
                ToolTip = CandidateGridViewToolTip(),
                Visible = false
            };

            gridView.ColumnHeaderClick += OnCandidateGridViewColumnHeaderClicked;
            gridView.SelectedItemsChanged += OnSelectedItemsChanged;
            gridView.KeyDown += OnCandidateGridViewKeyDown;
            gridView.MouseDown += OnMouseDownGridView;

            gridView.Columns.Add(new GridColumn
            {
                HeaderText = ColumnHeaders.Icon.Text,
                Editable = false,
                Resizable = false,
                DataCell = new ImageViewCell { Binding = Binding.Property<ComponentData, Image>(r => r.Icon) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.Name.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.Name) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.NickName.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.NickName) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.Groups.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.Groups) }
            });

            return gridView;
        }

        static string CandidateGridViewToolTip()
        {
            return "Add to Left / Right ( \u2190 / \u2192 )\n" +
                "Unselect All ( Esc )";
        }

        void OnCandidateGridViewColumnHeaderClicked(object sender, GridColumnEventArgs e) => SortByColumn(e.Column);

        void SortByColumn(GridColumn column)
        {
            // 
            switch (column.HeaderText)
            {
                case var h when h == ColumnHeaders.Name.Text:
                _candidateRows.Sort = (r1, r2) => String.Compare(r1.Name, r2.Name);
                break;

                case var h when h == ColumnHeaders.NickName.Text:
                _candidateRows.Sort = (r1, r2) => String.Compare(r1.NickName, r2.NickName);
                break;

                case var h when h == ColumnHeaders.Groups.Text:
                _candidateRows.Sort = (r1, r2) => String.Compare(r1.Groups, r2.Groups);
                break;
            }
        }

        void OnSelectedItemsChanged(object sender, EventArgs e)
        {
            if (sender is GridView gridView)
            {
                // Change DrawArea Items
                AddDrawAreaItems(new GridView[] { _candidateGridView });

                // Change Zoom Objects
                var selectedItems = gridView.SelectedItems?
                    .OfType<ComponentData>().ToList();

                if (selectedItems.Count == 0)
                {
                    SetCurrentView();
                    return;
                }

                ZoomSelected(selectedItems);
            }
        }

        void OnCandidateGridViewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Keys.Escape:
                if (sender is GridView gridView)
                {
                    gridView.UnselectAll();
                }
                e.Handled = true;
                break;

                case Keys.Left:
                AddParamData(_outputRows, ParamTableNames.Left);
                e.Handled = true;
                break;

                case Keys.Right:
                AddParamData(_inputRows, ParamTableNames.Right);
                e.Handled = true;
                break;
            }

        }

        void ZoomSelected(IEnumerable<ComponentData> items)
        {
            var aggregatedBounds = items
                .Select(data => data.Bounds)
                .Aggregate(RectangleF.Union);

            var view = CreateNamedView(aggregatedBounds);

            if (view != null && Instances.ActiveCanvas is GH_Canvas canvas)
                view.SetToViewport(canvas, _namedViewLength);
        }

        void SetCurrentView()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
                _ghNamedView.SetToViewport(canvas, _namedViewLength);
        }

        void AddDrawAreaItems(GridView[] gridViews)
        {
            var componentData = gridViews.SelectMany(gridView => gridView.SelectedItems.OfType<ComponentData>()).ToList();
            if (componentData.Count == 0)
            {
                _drawArea.Items = Enumerable.Empty<ComponentData>();
                return;
            }

            _drawArea.Items = componentData;
            _drawArea.IsButtonChecked = true;
        }

        GH_NamedView CreateNamedView(RectangleF bound)
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                bound.Inflate(bound.Size * 0.05f);
                var view = new GH_NamedView
                {
                    Point = bound.Center.ToSD(),
                    Type = GH_NamedViewType.center,
                    Zoom = new[] {
                        _ghNamedView.Zoom,
                        Convert.ToSingle(canvas.Viewport.Width / bound.Width),
                        Convert.ToSingle(canvas.Viewport.Height / bound.Height)
                    }.Min()
                };

                return view;
            }

            return null;
        }
        #endregion

        #region Add Buttons for Output and Input
        IEnumerable<Control> CreateAddButtons()
        {
            var addLeftButton = new Button { Text = "Add to Left" };
            addLeftButton.Click += (s, e) => AddParamData(_outputRows, ParamTableNames.Left);
            
            var addRightButton = new Button { Text = "Add to Right" };
            addRightButton.Click += (s, e) => AddParamData(_inputRows, ParamTableNames.Right);

            return new Control[] { null, addLeftButton, null, addRightButton, null };
        }

        void AddParamData(FilterCollection<ComponentData> collection, ParamTableNames name)
        {
            var selectedObjects = _ghDocument?.SelectedObjects().ToList();

            List<ComponentData> selectedItems;
            if (selectedObjects.Count != 0)
            {
                selectedItems = selectedObjects.Select(obj => new ComponentData(obj)).ToList();
                ShowStatusMessage("Added component from canvas...");
            }
            else
            {
                selectedItems = _candidateGridView.SelectedItems.OfType<ComponentData>().ToList();
            }


            if (selectedItems.Count == 0) return;

            var guids = collection.Select(r => r.InstanceGuid);
            
            foreach (var item in selectedItems)
            {
                if (item.IsComponent)
                {
                    if (name == ParamTableNames.Left)
                    {
                        item.Params.Output
                            .Where(param => !guids.Contains(param.InstanceGuid)).ToList()
                            .ForEach(param => { _outputRows.Add(new ComponentData(param)); });
                    }
                    else if (name == ParamTableNames.Right)
                    {
                        item.Params.Input
                            .Where(param => !guids.Contains(param.InstanceGuid)).ToList()
                            .ForEach(param => { _inputRows.Add(new ComponentData(param)); });
                    }
                }
                else if (item.IsParam)
                {
                    if (!guids.Contains(item.InstanceGuid))
                    {
                        collection.Add(item);
                    }
                }
            }
        }
        #endregion

        #region Left GridView
        GridView CreateLeftGridView()
        {
            var gridView = new GridView
            {
                ID = "LeftGridView",
                ShowHeader = true,
                AllowMultipleSelection = true,
                DataStore = _outputRows,
                ToolTip = LeftGridViewToolTip()
            };

            gridView.KeyDown += OnKeyDownLeftGridView;
            gridView.MouseDown += OnMouseDownGridView;
            gridView.MouseUp += OnMouseUpGridView;

            gridView.Columns.Add(new GridColumn
            {
                HeaderText = ColumnHeaders.Icon.Text,
                Editable = false,
                Resizable = false,
                DataCell = new ImageViewCell { Binding = Binding.Property<ComponentData, Image>(r => r.Icon) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.Name.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.Name) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.NickName.Text,
                Editable = true,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.NickName) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.Groups.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.Groups) }
            });

            gridView.Columns.Add(new GridColumn
            {
                HeaderText = ColumnHeaders.DrawIcon.Text,
                Editable = true,
                DataCell = new ComboBoxCell
                {
                    DataStore = ComponentData.DrawIconOptions,
                    Binding = Binding.Property<ComponentData, object>(r => r.DrawIcon)
                }
            });

            return gridView;
        }

        static string LeftGridViewToolTip()
        {
            return "Reorder Rows ( Ctrl + \u2191/\u2193 )\n" +
                "Add/Remove Wired Params (\u2192 / \u2190)\n" +
                "Delete Rows ( Del )\n" +
                "Unselect All ( Esc )";
        }

        void OnKeyDownLeftGridView(object sender, KeyEventArgs e)
        {
            switch (e.Key, e.Modifiers)
            {
                case (Keys.Up, Keys.Control):
                {
                    if (sender is GridView gridView)
                    {
                        MoveRowsUp(gridView, _outputRows);
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Down, Keys.Control):
                {
                    if (sender is GridView gridView)
                    {
                        MoveRowsDown(gridView, _outputRows);
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Left, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        RemoveWiredInputParamData(gridView.SelectedItems.OfType<ComponentData>());
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Right, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        AddWiredInputParamData(gridView.SelectedItems.OfType<ComponentData>());
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Delete, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        gridView.SelectedItems.OfType<ComponentData>().ToList()
                            .ForEach(item => _outputRows.Remove(item));
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Escape, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        gridView.UnselectAll();
                    }
                    e.Handled = true;
                    break;
                }
            }
        }
        #endregion

        #region Right GridView
        GridView CreateRightGridView()
        {
            var gridView = new GridView
            {
                ID = "RightGridView",
                ShowHeader = true,
                AllowMultipleSelection = true,
                DataStore = _inputRows,
                ToolTip = RightGridViewToolTip()
            };

            gridView.KeyDown += OnKeyDownRightGridView;
            gridView.MouseDown += OnMouseDownGridView;
            gridView.MouseUp += OnMouseUpGridView;

            gridView.Columns.Add(new GridColumn
            {
                HeaderText = ColumnHeaders.Icon.Text,
                Editable = false,
                Resizable = false,
                DataCell = new ImageViewCell { Binding = Binding.Property<ComponentData, Image>(r => r.Icon) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.Name.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.Name) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.NickName.Text,
                Editable = true,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.NickName) }
            });

            gridView.Columns.Add(new GridColumn
            {
                Sortable = true,
                HeaderText = ColumnHeaders.Groups.Text,
                Editable = false,
                DataCell = new TextBoxCell { Binding = Binding.Property<ComponentData, string>(r => r.Groups) }
            });

            gridView.Columns.Add(new GridColumn
            {
                HeaderText = ColumnHeaders.DrawIcon.Text,
                Editable = true,
                DataCell = new ComboBoxCell
                {
                    DataStore = ComponentData.DrawIconOptions,
                    Binding = Binding.Property<ComponentData, object>(r => r.DrawIcon)
                }
            });

            gridView.Columns.Add(new GridColumn
            {
                HeaderText = ColumnHeaders.WireDisplay.Text,
                Editable = true,
                DataCell = new ComboBoxCell
                {
                    DataStore = ComponentData.WireDisplayOptions,
                    Binding = Binding.Property<ComponentData, object>(r => r.WireDisplay)
                }
            });

            return gridView;
        }

        static string RightGridViewToolTip()
        {
            return "Reorder Rows ( Ctrl + \u2191/\u2193 )\n" +
                "Add/Remove Wired Params (\u2190 / \u2192)\n" +
                "Delete Rows ( Del )\n" +
                "Unselect All ( Esc )";
        }

        void OnKeyDownRightGridView(object sender, KeyEventArgs e)
        {
            switch (e.Key, e.Modifiers)
            {
                case (Keys.Up, Keys.Control):
                {
                    if (sender is GridView gridView)
                    {
                        MoveRowsUp(gridView, _inputRows);
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Down, Keys.Control):
                {
                    if (sender is GridView gridView)
                    {
                        MoveRowsDown(gridView, _inputRows);
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Left, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        AddWiredOutputParamData(gridView.SelectedItems.OfType<ComponentData>());
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Right, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        RemoveWiredOutputParamData(gridView.SelectedItems.OfType<ComponentData>());
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Delete, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        gridView.SelectedItems.OfType<ComponentData>().ToList()
                            .ForEach(item => _inputRows.Remove(item));
                    }
                    e.Handled = true;
                    break;
                }

                case (Keys.Escape, Keys.None):
                {
                    if (sender is GridView gridView)
                    {
                        gridView.UnselectAll();
                    }
                    e.Handled = true;
                    break;
                }
            }
        }
        #endregion

        #region Common Methods for Left and Right GridViews

        void OnMouseUpGridView(object sender, MouseEventArgs e)
        {
            // This method allows editing an editable cell to start immediately on clicking. 

            if (sender is GridView gridView)
            {
                switch (e.Buttons, e.Modifiers)
                {
                    case (MouseButtons.Primary, Keys.None):
                    {
                        var gridCell = gridView.GetCellAt(e.Location);

                        if (gridCell == null || gridCell.RowIndex < 0 || gridCell.ColumnIndex < 0) return;

                        if (gridCell.Column.Editable && !gridView.IsEditing)
                        {
                            gridView.CancelEdit();
                            gridView.BeginEdit(gridCell.RowIndex, gridCell.ColumnIndex);
                            e.Handled = true;
                        }
                        break;
                    }
                }
            }
        }

        void OnMouseDownGridView(object sender, MouseEventArgs e)
        {
            if (sender is GridView gridView)
            {
                switch (e.Buttons, e.Modifiers)
                {
                    case (MouseButtons.Primary, Keys.None):
                    {
                        e.Handled = ToggleRowSelection(gridView, e.Location);
                        break;
                    }

                    case (MouseButtons.Alternate, Keys.None):
                    {
                        if (gridView.ID == "CandidateGridView") return;
                        gridView.ContextMenu = CreateContextMenuGridView(gridView, e.Location);
                        return;
                    }
                }
            }
        }

        static bool ToggleRowSelection(GridView gridView, PointF location)
        {
            var gridCell = gridView.GetCellAt(location);

            if (gridCell == null || gridCell.RowIndex < 0 || gridCell.ColumnIndex < 0) return false;

            if (gridCell.ColumnIndex <= ColumnHeaders.Name.Enum)
            {
                if (gridView.SelectedRows.Contains(gridCell.RowIndex))
                {
                    gridView.UnselectRow(gridCell.RowIndex);
                }
                else
                {
                    gridView.SelectRow(gridCell.RowIndex);
                }

                gridView.Focus();

                return true;
            }
            else
            {
                return false;
            }
        }

        static void MoveRowsUp(GridView gridView, FilterCollection<ComponentData> collection)
        {
            var selectedRows = gridView.SelectedRows.OrderBy(r => r).ToList();

            if (selectedRows.Count == 0 || selectedRows.First() == 0) return;

            foreach (int index in selectedRows)
            {
                var temp = collection[index];
                collection.RemoveAt(index);
                collection.Insert(index - 1, temp);
                gridView.SelectRow(index - 1);
            }

            gridView.Focus();
        }

        static void MoveRowsDown(GridView gridView, FilterCollection<ComponentData> collection)
        {
            var selectedRows = gridView.SelectedRows.OrderByDescending(r => r).ToList();

            if (selectedRows.Count == 0 || selectedRows.First() == collection.Count - 1) return;

            foreach (int index in selectedRows)
            {
                var temp = collection[index];
                collection.RemoveAt(index);
                collection.Insert(index + 1, temp);
                gridView.SelectRow(index + 1);
            }

            gridView.Focus();
        }

        void AddWiredInputParamData(IEnumerable<ComponentData> outputRows)
        {
            _rightGridView.UnselectAll();

            var recipients = outputRows.Select(row => row.GhObject)
                                        .OfType<IGH_Param>()
                                        .SelectMany(param => param.Recipients);

            foreach (var recipient in recipients)
            {
                if (_inputRows.Any(row => row.InstanceGuid == recipient.InstanceGuid))
                {
                    _inputRows.Where(row => row.InstanceGuid == recipient.InstanceGuid).ToList()
                                .ForEach(row => _rightGridView.SelectRow(_inputRows.IndexOf(row)));
                }
                else
                {
                    _inputRows.Add(new ComponentData(recipient));
                    _inputRows.Refresh();
                    _rightGridView.SelectRow(_inputRows.Count - 1);
                }
            }
        }

        void RemoveWiredInputParamData(IEnumerable<ComponentData> outputRows)
        {
            var recipients = outputRows.Select(row => row.GhObject)
                                        .OfType<IGH_Param>()
                                        .SelectMany(param => param.Recipients);

            foreach (var recipient in recipients)
            {
                if (!_inputRows.Any(row => row.InstanceGuid == recipient.InstanceGuid)) { continue; }

                _inputRows.Where(row => row.InstanceGuid == recipient.InstanceGuid).ToList()
                            .ForEach(row => _inputRows.Remove(row));

                _inputRows.Refresh();
            }
        }

        void AddWiredOutputParamData(IEnumerable<ComponentData> inputRows)
        {
            _leftGridView.UnselectAll();

            var sources = inputRows.Select(row => row.GhObject)
                                    .OfType<IGH_Param>()
                                    .SelectMany(param => param.Sources);

            foreach (var source in sources)
            {
                if (_outputRows.Any(row => row.InstanceGuid == source.InstanceGuid))
                {
                    _outputRows.Where(row => row.InstanceGuid == source.InstanceGuid).ToList()
                                .ForEach(row => _leftGridView.SelectRow(_outputRows.IndexOf(row)));
                }
                else
                {
                    _outputRows.Add(new ComponentData(source));
                    _outputRows.Refresh();
                    _leftGridView.SelectRow(_outputRows.Count - 1);
                }
            }
        }

        void RemoveWiredOutputParamData(IEnumerable<ComponentData> inputRows)
        {
            var sources = inputRows.Select(row => row.GhObject)
                                    .OfType<IGH_Param>()
                                    .SelectMany(param => param.Sources);

            foreach (var source in sources)
            {
                if (!_outputRows.Any(row => row.InstanceGuid == source.InstanceGuid)) { continue; }

                _outputRows.Where(row => row.InstanceGuid == source.InstanceGuid).ToList()
                            .ForEach(row => _outputRows.Remove(row));

                _outputRows.Refresh();
            }
        }
        #endregion

        #region ContextMenu

        static ContextMenu CreateContextMenuGridView(GridView gridView, PointF location)
        {
            var gridCell = gridView.GetCellAt(location);

            if (gridCell == null || gridCell.RowIndex < 0 || gridCell.ColumnIndex < 0) return null;

            if (gridCell.ColumnIndex == ColumnHeaders.NickName.Enum)
            {
                SelectNicknameIfNotSelected(gridView, location);
                ModifySelectedNicknameDialog(gridView, location);
                return null;
            }

            else if (gridCell.ColumnIndex == ColumnHeaders.DrawIcon.Enum)
            {
                SubMenuItem selectedRowsMenu = new() { Text = "Selected Params..." };

                ButtonMenuItem button0 = new() { Text = ComponentData.DrawIconOptions[0] };
                ButtonMenuItem button1 = new() { Text = ComponentData.DrawIconOptions[1] };
                ButtonMenuItem button2 = new() { Text = ComponentData.DrawIconOptions[2] };

                button0.Click += (s, e) => ModifySelectedComponentData(gridView, ColumnHeaders.DrawIcon.Enum, ComponentData.DrawIconOptions[0]);
                button1.Click += (s, e) => ModifySelectedComponentData(gridView, ColumnHeaders.DrawIcon.Enum, ComponentData.DrawIconOptions[1]);
                button2.Click += (s, e) => ModifySelectedComponentData(gridView, ColumnHeaders.DrawIcon.Enum, ComponentData.DrawIconOptions[2]);

                selectedRowsMenu.Items.AddRange(new MenuItem[] { button0, button1, button2 });

                ContextMenu contextMenu = new();
                contextMenu.Items.Add(selectedRowsMenu);
                contextMenu.Items.Add(new SeparatorMenuItem());
                contextMenu.Items.AddRange(CommonContextMenuItems(gridView));

                return contextMenu;
            }

            else if (gridCell.ColumnIndex == ColumnHeaders.WireDisplay.Enum)
            {
                ButtonMenuItem selectedRowsMenu = new() { Text = "Selected Params..." };

                ButtonMenuItem button0 = new() { Text = ComponentData.WireDisplayOptions[0] };
                ButtonMenuItem button1 = new() { Text = ComponentData.WireDisplayOptions[1] };
                ButtonMenuItem button2 = new() { Text = ComponentData.WireDisplayOptions[2] };

                button0.Click += (s, e) => ModifySelectedComponentData(gridView, ColumnHeaders.WireDisplay.Enum, ComponentData.WireDisplayOptions[0]);
                button1.Click += (s, e) => ModifySelectedComponentData(gridView, ColumnHeaders.WireDisplay.Enum, ComponentData.WireDisplayOptions[1]);
                button2.Click += (s, e) => ModifySelectedComponentData(gridView, ColumnHeaders.WireDisplay.Enum, ComponentData.WireDisplayOptions[2]);

                selectedRowsMenu.Items.AddRange(new MenuItem[] { button0, button1, button2 });

                ContextMenu contextMenu = new();
                contextMenu.Items.Add(selectedRowsMenu);
                contextMenu.Items.Add(new SeparatorMenuItem());
                contextMenu.Items.AddRange(CommonContextMenuItems(gridView));

                return contextMenu;
            }

            else
            {
                ContextMenu contextMenu = new();
                contextMenu.Items.AddRange(CommonContextMenuItems(gridView));

                return contextMenu;
            }
        }

        static MenuItem[] CommonContextMenuItems(GridView gridView)
        {
            ButtonMenuItem button0 = new() { Text = "Clear Table" };
            button0.Click += (s, e) => ClearRows(gridView);

            ButtonMenuItem button1 = new() { Text = "Remove Selected" };
            button1.Click += (s, e) => RemoveSelectedRows(gridView);

            return new[] { button0, button1 };
        }

        static void SelectNicknameIfNotSelected(GridView gridView, PointF location)
        {
            // This method makes sure that an editable text cell can be selected when the RMB is clicked on it.

            var gridCell = gridView.GetCellAt(location);

            if (gridCell == null || gridCell.RowIndex < 0 || gridCell.ColumnIndex < 0) return;

            if (gridCell.ColumnIndex == ColumnHeaders.NickName.Enum)
            {
                if (!gridView.SelectedRows.Contains(gridCell.RowIndex))
                {
                    gridView.UnselectAll();
                    gridView.SelectRow(gridCell.RowIndex);
                }
            }
        }

        static void ModifySelectedNicknameDialog(GridView gridView, PointF location)
        {
            var selectedRows = gridView.SelectedRows.ToList();

            if (selectedRows.Count == 0) return;

            var preservedNicknameAndIndex = gridView.SelectedItems.OfType<ComponentData>()
                .Select(item => item.NickName)
                .Zip(selectedRows, (item, row) => (item, row)).ToArray();

            Form contextMenu = new()
            {
                WindowStyle = WindowStyle.None,
                Resizable = false,
                ShowInTaskbar = false,
                AutoSize = true,
                Location = new Point(gridView.PointToScreen(location)),
                Topmost = true,
            };
            contextMenu.UseRhinoStyle();
            contextMenu.LostFocus += (s, e) => { contextMenu.Close(); };

            TextBox textBox = new() { PlaceholderText = "Type Selected Nickname..." };
            textBox.KeyDown += (s, e) =>
            {
                if (e.Key == Keys.Enter) contextMenu.Close();

                else if (e.Key == Keys.Escape)
                {
                    if (gridView.DataStore is FilterCollection<ComponentData> collection)
                    {
                        foreach ((var nickname, var index) in preservedNicknameAndIndex)
                        {
                            collection[index].NickName = nickname;
                            collection.Refresh();
                        }
                    }
                    contextMenu.Close();
                }

                else if (e.Key == Keys.Z && e.Modifiers == Keys.Control)
                {
                    if (gridView.DataStore is FilterCollection<ComponentData> collection)
                    {
                        foreach ((var nickname, var index) in preservedNicknameAndIndex)
                        {
                            collection[index].NickName = nickname;
                            collection.Refresh();
                        }
                    }
                }
            };
            textBox.TextChanging += ModifySelectedNickname(gridView);

            Panel separator = new()
            {
                BackgroundColor = SystemColors.DisabledText,
                Height = 2
            };

            Label clearAllButton = new() { Text = "Clear Table" };
            var labelHeight = (int)(2.5 * clearAllButton.Font.Size);
            clearAllButton.Size = new Size(-1, labelHeight);

            ImageView dummyIcon1 = new() { Size = new Size(16, 16) };

            Label removeSelectedButton = new()
            {
                Text = "Remove Selected",
                Size = new Size(-1, labelHeight)
            };

            ImageView dummyIcon2 = new() { Size = new Size(16, 16) };

            StackLayout menuButtonLayout1 = new()
            {
                Orientation = Orientation.Horizontal,
                VerticalContentAlignment = VerticalAlignment.Center,
                Spacing = 10,
                Items = { dummyIcon1, clearAllButton },
            };
            menuButtonLayout1.MouseMove += (s, e) => menuButtonLayout1.BackgroundColor = SystemColors.Selection;
            var defaultBackgroundColor = new Color(menuButtonLayout1.BackgroundColor);
            menuButtonLayout1.MouseLeave += (s, e) => menuButtonLayout1.BackgroundColor = defaultBackgroundColor;
            menuButtonLayout1.MouseUp += (s, e) =>
            {
                ClearRows(gridView);
                contextMenu.Close();
            };

            StackLayout menuButtonLayout2 = new()
            {
                Orientation = Orientation.Horizontal,
                VerticalContentAlignment = VerticalAlignment.Center,
                Spacing = 10,
                Items = { dummyIcon2, removeSelectedButton }
            };
            menuButtonLayout2.MouseMove += (s, e) => menuButtonLayout2.BackgroundColor = SystemColors.Selection;
            menuButtonLayout2.MouseLeave += (s, e) => menuButtonLayout2.BackgroundColor = defaultBackgroundColor;
            menuButtonLayout2.MouseUp += (s, e) =>
            {
                RemoveSelectedRows(gridView);
                contextMenu.Close();
            };

            DynamicLayout layout = new() { Padding = new Padding(5), Spacing = new Size(0, 2) };
            layout.Add(textBox);
            layout.Add(separator);
            layout.Add(menuButtonLayout1);
            layout.Add(menuButtonLayout2);

            contextMenu.Content = layout;
            contextMenu.Owner = gridView.ParentWindow;
            contextMenu.Show();
        }

        static EventHandler<TextChangingEventArgs> ModifySelectedNickname(GridView gridView)
        {
            return (s, e) =>
            {
                var selectedRows = gridView.SelectedRows.ToList();

                if (selectedRows.Count == 0) return;

                if (gridView.DataStore is FilterCollection<ComponentData> collection)
                {
                    foreach (var index in selectedRows)
                    {
                        collection[index].NickName = e.NewText;
                    }

                    collection.Refresh();
                }
            };
        }

        static void ModifySelectedComponentData(GridView gridView, int columnToModify, object value)
        {
            var selectedRows = gridView.SelectedRows.ToList();

            if (selectedRows.Count == 0) return;

            if (gridView.DataStore is FilterCollection<ComponentData> collection)
            {
                if (columnToModify == ColumnHeaders.DrawIcon.Enum)
                {
                    foreach (var row in selectedRows)
                    {
                        collection[row].DrawIcon = value.ToString();
                    }

                    collection.Refresh();

                    return;
                }
                else if (columnToModify == ColumnHeaders.WireDisplay.Enum)
                {
                    foreach (var index in selectedRows)
                    {
                        collection[index].WireDisplay = value.ToString();
                    }

                    collection.Refresh();

                    return;
                }
            }
        }

        static void ClearRows(GridView gridView)
        {
            if (gridView.DataStore is FilterCollection<ComponentData> collection)
            {
                collection.Clear();
                collection.Refresh();
            }
        }

        static void RemoveSelectedRows(GridView gridView)
        {
            var selectedRows = gridView.SelectedRows.OrderByDescending(r => r).ToList();

            if (selectedRows.Count == 0) return;

            if (gridView.DataStore is FilterCollection<ComponentData> collection)
            {
                foreach (var index in selectedRows)
                {
                    collection.RemoveAt(index);
                }

                collection.Refresh();
            }
        }
        #endregion

        #region Connect Button
        IEnumerable<Control> WireButtons()
        {
            var wireButton = new Button { Text = "Wire" };
            wireButton.Click += OnWireButtonClicked;

            var unwireButton = new Button { Text = "Unwire" };
            unwireButton.Click += OnUnwireButtonClicked;

            var zoomButton = CreateZoomToggleButton();

            return new Control[] { null, wireButton, null, unwireButton, null, zoomButton, null };
        }

        void OnWireButtonClicked(object sender, EventArgs e)
        {
            WireComponents();
        }

        void OnUnwireButtonClicked(object sender, EventArgs e)
        {
            UnwireComponents();
        }

        void WireComponents()
        {
            var outputParams = _leftGridView.SelectedRows
                .OrderBy(i => i)
                .Select(i => _outputRows[i])
                .Select(r => r.GhObject is IGH_Param p ? p : null);

            var inputParams = _rightGridView.SelectedRows
                .OrderBy(i => i)
                .Select(i => _inputRows[i])
                .Select(r => r.GhObject is IGH_Param p ? p : null);

            foreach (var input in inputParams)
            {
                _ghDocument.UndoUtil.RecordWireEvent("WireTools, Wire", input);
                
                foreach (var output in outputParams)
                {
                    if (input.Sources.Contains(output))
                    {
                        input.Sources.Remove(output);
                    }

                    input.AddSource(output);
                }
            }

            Recompute(false);
        }

        void UnwireComponents()
        {
            var outputParams = _leftGridView.SelectedItems.OfType<ComponentData>()
                .Select(i => i.GhObject is IGH_Param p ? p : null);

            var inputParams = _rightGridView.SelectedItems.OfType<ComponentData>()
                .Select(i => i.GhObject is IGH_Param p ? p : null);

            foreach (var input in inputParams)
            {
                _ghDocument.UndoUtil.RecordWireEvent("WireTools, Unwire", input);
                
                foreach (var output in outputParams)
                {
                    if (input.Sources.Contains(output))
                    {
                        input.RemoveSource(output);
                    }
                }
            }

            Recompute(false);
        }

        void Recompute(bool expireAllObjects)
        {
            _ghDocument?.NewSolution(expireAllObjects);
        }

        ToggleButton CreateZoomToggleButton()
        {
            ToggleButton button = new()
            {
                Text = "□ Zoom Selected ",
                Checked = false
            };

            button.CheckedChanged += (s, e) =>
            {
                if (button.Checked)
                {
                    CreateCurrentView();
                    AddDrawAreaItems(new GridView[] { _leftGridView, _rightGridView });
                    ChangeZoomedView();
                    button.Text = "▣ Zoom Selected";
                    _leftGridView.SelectionChanged += ChangeZoomedViewSelectionChanged();
                    _rightGridView.SelectionChanged += ChangeZoomedViewSelectionChanged();
                }
                else
                {
                    _drawArea.IsButtonChecked = false;
                    SetCurrentView();
                    button.Text = "□ Zoom Selected";
                    _leftGridView.SelectionChanged -= ChangeZoomedViewSelectionChanged();
                    _rightGridView.SelectionChanged -= ChangeZoomedViewSelectionChanged();
                }
            };

            return button;
        }

        EventHandler<EventArgs> ChangeZoomedViewSelectionChanged()
        {
            return (s, e) =>
            {
                AddDrawAreaItems(new GridView[] { _leftGridView, _rightGridView });
                ChangeZoomedView();
            };
        }

        void ChangeZoomedView()
        {
            var leftSelectedItems = _leftGridView.SelectedItems?
                .OfType<ComponentData>().ToList();

            var rightSelectedItems = _rightGridView.SelectedItems?
                .OfType<ComponentData>().ToList();

            if (leftSelectedItems.Count == 0 && rightSelectedItems.Count == 0)
            {
                SetCurrentView();
                return;
            }

            var items = leftSelectedItems
                .Concat(rightSelectedItems);

            ZoomSelected(items);
        }
        #endregion

        #region Overrides
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);

            if (string.IsNullOrEmpty(_searchBox.Text)) RefreshComponentData();
            else RefreshLeftRightComponentData();
        }

        protected override void OnClosed(EventArgs e)
        {
            _drawArea.Close();
            Instances.DocumentEditor.VisibleChanged -= OnVisibleChanged;
            base.OnClosed(e);
        }

        void OnVisibleChanged(object sender, EventArgs e)
        {
            this.Visible = Instances.DocumentEditor.Visible;
        }
        #endregion
    }

    static class ConnectWire
    {
        internal static void ShowForm()
        {
            if (Instances.ActiveCanvas?.Document is not null)
            {
                _ = new ConnectWireForm();
            }
            else
            {
                MessageBox.Show(
                    "No active document found. Please open or create a new document to proceed.",
                    "Wire Tools",
                    MessageBoxButtons.OK,
                    MessageBoxType.Warning
                    );
            }
        }
    }
}


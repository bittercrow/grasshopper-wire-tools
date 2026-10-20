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
        readonly FilterCollection<ComponentData> _candidateRows = new();
        readonly FilterCollection<ComponentData> _inputRows = new();
        readonly FilterCollection<ComponentData> _outputRows = new();
        readonly GridView _candidateGridView;
        readonly GridView _leftGridView;
        readonly GridView _rightGridView;
        List<int> _preservedSelectedCandidateRows = new();
        List<int> _preservedSelectedOutputRows = new();
        List<int> _preservedSelectedInputRows = new();
        readonly SearchBox _searchBox;
        GH_Document _ghDocument;
        readonly GH_NamedView _ghNamedView = new();
        readonly int _namedViewLength = 200;
        readonly float _zoomFactor = 2;

        /// <summary>
        /// Initializes a new instance of the ConnectWireForm class.
        /// </summary>
        internal ConnectWireForm()
        {
            //HACK: TryUpdateGhDocument();
            var editor = Instances.EtoDocumentEditor;

            // Layout
            var layout = new DynamicLayout
            {
                Padding = new Padding(5),
                Spacing = new Size(5, 10)
            };

            // Row 1: SearchBox and Candidate List
            layout.BeginCentered();
            _searchBox = CreateSearchBox();
            layout.Add(_searchBox);
            _candidateGridView = CreateCandidateGridView();
            layout.Add(_candidateGridView);
            layout.EndCentered();

            // Search FilterCollection
            _candidateRows.Filter = SearchTextFilter;

            // Row 2: Update Button
            layout.AddSeparateRow(null, null, false, false, CreateAddButtons());

            // Row 3: Input Param List and Output Param List
            layout.BeginVertical(yscale: true);
            layout.BeginHorizontal();
            _leftGridView = CreateLeftGridView();
            layout.Add(_leftGridView, xscale: true, yscale: true);
            _rightGridView = CreateRightGridView();
            layout.Add(_rightGridView, xscale: true, yscale: true);
            layout.EndHorizontal();
            layout.EndVertical();

            // Row 4: Buttons
            layout.AddSeparateRow(null, null, false, false, WireButtons());

            // Form
            Title = "Connect Wire";
            Padding = new Padding(5);
            Owner = editor ?? throw new InvalidOperationException("Grasshopper not found.");
            Content = layout;
            Icon = WireTools.Properties.Resources.AppIcon.ToEto();
            this.UseRhinoStyle();
        }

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
            return searchBox;
        }

        void OnSearchTextChanging(object sender, TextChangingEventArgs e)
        {
            if (string.IsNullOrEmpty(e.OldText) && !string.IsNullOrEmpty(e.NewText))
            {
                //HACK: RefreshComponentData();
                SetCurrentView();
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

        bool TryUpdateGhDocument()
        {
            var doc = Instances.ActiveCanvas?.Document;
            if (doc == null)
            {
                return false;
            }

            _ghDocument = doc;
            return true;
        }

        bool TryBuildRows()
        {
            if (_ghDocument == null)
            {
                return false;
            }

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
                .Select(item => item.GhObject)
                .ToArray();

            collection.Clear();

            foreach (var item in items)
            {
                collection.Add(new ComponentData(item));
            }

            collection.Refresh();

            return true;
        }

        void SetCurrentView()
        {
            var canvas = Instances.ActiveCanvas;
            if (canvas != null)
            {
                _ghNamedView.Zoom = _zoomFactor;
                _ghNamedView.LoadFromViewport(canvas.Viewport, GH_NamedViewType.center);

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

            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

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
                ShowHeader = true,
                AllowMultipleSelection = true,
                DataStore = _candidateRows,
                ContextMenu = CreateContextMenu(),
                Visible = false
            };

            gridView.ColumnHeaderClick += OnCandidateGridViewColumnHeaderClicked;
            gridView.SelectedItemsChanged += OnSelectedItemsChanged;
            gridView.KeyDown += OnCandidateGridViewKeyDown;
            gridView.CellClick += OnCellClickCandidateGridView;
            gridView.MouseUp += OnMouseUpCandidateGridView;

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
                if (!gridView.SelectedItems.Any())
                {
                    CurrentView();
                    return;
                }

                var allBounds = gridView.SelectedItems.OfType<ComponentData>()
                    .Select(data => data.Bounds);

                CandidateView(allBounds);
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
                AddOutputParamData();
                e.Handled = true;
                break;

                case Keys.Right:
                AddInputParamData();
                e.Handled = true;
                break;
            }

        }

        void CurrentView()
        {
            var canvas = Instances.ActiveCanvas;
            if (canvas != null)
            {
                _ghNamedView.SetToViewport(canvas, _namedViewLength);
            }
        }

        void CandidateView(IEnumerable<RectangleF> rectangleFs)
        {
            var allBounds = rectangleFs
                    .Aggregate(RectangleF.Union);

            var canvas = Instances.ActiveCanvas;
            if (canvas != null)
            {
                var view = CreateNamedView(allBounds);
                view.SetToViewport(canvas, _namedViewLength);
            }

        }

        GH_NamedView CreateNamedView(RectangleF bound)
        {
            var canvas = Instances.ActiveCanvas;
            if (canvas != null)
            {
                var view = new GH_NamedView
                {
                    Point = new PointF(
                            bound.X + bound.Width * 0.5f,
                            bound.Y + bound.Height * 0.5f
                        ).ToSD(),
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

        void OnCellClickCandidateGridView(object sender, GridCellMouseEventArgs e)
        {
            if (e.Row >= 0 && sender is GridView gridView)
            {
                if (e.GridColumn.HeaderText == ColumnHeaders.Icon.Text || e.GridColumn.HeaderText == ColumnHeaders.Name.Text)
                {
                    if (_preservedSelectedCandidateRows.Contains(e.Row))
                    {
                        _preservedSelectedCandidateRows.Remove(e.Row);
                    }
                    else
                    {
                        _preservedSelectedCandidateRows.Add(e.Row);
                    }

                    gridView.SelectedRows = _preservedSelectedCandidateRows.ToArray();

                    e.Handled = true;
                }
            }
        }

        void OnMouseUpCandidateGridView(object sender, MouseEventArgs e)
        {
            if (sender is GridView gridView)
            {
                _preservedSelectedCandidateRows = gridView.SelectedRows.ToList();
            }
        }
        #endregion

        #region Add Buttons for Output and Input
        IEnumerable<Control> CreateAddButtons()
        {
            var addLeftButton = new Button { Text = "Add" };
            addLeftButton.Click += OnAddLeftButtonClicked;
            var addRightButton = new Button { Text = "Add" };
            addRightButton.Click += OnAddRightButtonClicked;

            return new Control[] { null, addLeftButton, null, addRightButton, null };
        }

        void OnAddLeftButtonClicked(object sender, EventArgs e)
        {
            AddOutputParamData();
        }

        void OnAddRightButtonClicked(object sender, EventArgs e)
        {
            AddInputParamData();
        }

        void AddOutputParamData()
        {
            var selectedItems = (!_candidateGridView.SelectedItems.Any() && _ghDocument != null)
                ? _ghDocument.SelectedObjects().Select(obj => new ComponentData(obj))
                : _candidateGridView.SelectedItems.OfType<ComponentData>();

            foreach (var item in selectedItems)
            {
                var guids = _outputRows.Select(r => r.InstanceGuid);

                if (item.GhObject is IGH_Component component)
                {
                    component.Params.Output
                        .Where(param => !guids.Contains(param.InstanceGuid)).ToList()
                        .ForEach(param => { _outputRows.Add(new ComponentData(param)); });
                }
                else if (item.GhObject is IGH_Param param)
                {
                    if (!guids.Contains(param.InstanceGuid))
                    {
                        _outputRows.Add(new ComponentData(param));
                    }
                }
            }
        }

        void AddInputParamData()
        {
            var selectedItems = (!_candidateGridView.SelectedItems.Any() && _ghDocument != null)
                ? _ghDocument.SelectedObjects().Select(obj => new ComponentData(obj))
                : _candidateGridView.SelectedItems.OfType<ComponentData>();

            var guids = _inputRows.Select(r => r.InstanceGuid);

            foreach (var item in selectedItems)
            {
                if (item.IsComponent)
                {
                    item.Params.Input
                        .Where(param => !guids.Contains(param.InstanceGuid)).ToList()
                        .ForEach(param => { _inputRows.Add(new ComponentData(param)); });
                }
                else if (item.IsParam)
                {
                    if (!guids.Contains(item.InstanceGuid))
                    {
                        _inputRows.Add(item);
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
                ShowHeader = true,
                AllowMultipleSelection = true,
                DataStore = _outputRows,
                ContextMenu = CreateContextMenu(),
                ToolTip = LeftGridViewToolTip()
            };

            gridView.ColumnHeaderClick += OnLeftGridViewColumnHeaderClicked;
            gridView.KeyDown += OnKeyDownLeftGridView;
            gridView.CellClick += OnCellClickLeftGridView;
            gridView.MouseUp += OnMouseUpLeftGridView;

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

            return gridView;
        }

        static string LeftGridViewToolTip()
        {
            return "Reorder Rows ( Ctrl + \u2191/\u2193 )\n" +
                "Add/Remove Wired Params (\u2192 / \u2190)\n" +
                "Delete Rows ( Del )\n" +
                "Unselect All ( Esc )";
        }

        void OnLeftGridViewColumnHeaderClicked(object sender, GridColumnEventArgs e)
        {
            throw new NotImplementedException();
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
        
        void OnCellClickLeftGridView(object sender, GridCellMouseEventArgs e)
        {
            if (e.Row >= 0 && sender is GridView gridView)
            {
                if (e.GridColumn.HeaderText == ColumnHeaders.Icon.Text || e.GridColumn.HeaderText == ColumnHeaders.Name.Text)
                {
                    if (_preservedSelectedOutputRows.Contains(e.Row))
                    {
                        _preservedSelectedOutputRows.Remove(e.Row);
                    }
                    else
                    {
                        _preservedSelectedOutputRows.Add(e.Row);
                    }

                    gridView.SelectedRows = _preservedSelectedOutputRows.ToArray();
                    
                    e.Handled = true;
                }
            }
        }

        void OnMouseUpLeftGridView(object sender, MouseEventArgs e)
        {
            if (sender is GridView gridView)
            {
                _preservedSelectedOutputRows = gridView.SelectedRows.ToList();
            }
        }
        #endregion

        #region Right GridView
        GridView CreateRightGridView()
        {
            var gridView = new GridView
            {
                ShowHeader = true,
                AllowMultipleSelection = true,
                DataStore = _inputRows,
                ContextMenu = CreateContextMenu(),
                ToolTip = RightGridViewToolTip()
            };

            gridView.ColumnHeaderClick += OnRightGridViewColumnHeaderClicked;
            gridView.KeyDown += OnKeyDownRightGridView;
            gridView.CellClick += OnCellClickRightGridView;
            gridView.MouseUp += OnMouseUpRightGridView;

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

        void OnRightGridViewColumnHeaderClicked(object sender, GridColumnEventArgs e)
        {
            throw new NotImplementedException();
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
        void OnCellClickRightGridView(object sender, GridCellMouseEventArgs e)
        {
            if (e.Row >= 0 && sender is GridView gridView)
            {
                if (e.GridColumn.HeaderText == ColumnHeaders.Icon.Text || e.GridColumn.HeaderText == ColumnHeaders.Name.Text)
                {
                    if (_preservedSelectedInputRows.Contains(e.Row))
                    {
                        _preservedSelectedInputRows.Remove(e.Row);
                    }
                    else
                    {
                        _preservedSelectedInputRows.Add(e.Row);
                    }

                    gridView.SelectedRows = _preservedSelectedInputRows.ToArray();

                    e.Handled = true;
                }
            }
        }

        void OnMouseUpRightGridView(object sender, MouseEventArgs e)
        {
            if (sender is GridView gridView)
            {
                _preservedSelectedInputRows = gridView.SelectedRows.ToList();
            }
        }
        #endregion

        #region Common Methods for Left and Right GridViews
        static void MoveRowsUp(GridView gridView, FilterCollection<ComponentData> collection)
        {
            var selectedRows = gridView.SelectedRows.OrderBy(r => r);

            if (!selectedRows.Any() || selectedRows.First() == 0) { return; }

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
            var selectedRows = gridView.SelectedRows.OrderByDescending(r => r);

            if (!selectedRows.Any() || selectedRows.First() == collection.Count - 1) { return; }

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

        #region Connect Button
        IEnumerable<Control> WireButtons()
        {
            var wireButton = new Button { Text = "Wire" };
            wireButton.Click += OnWireButtonClicked;

            var unwireButton = new Button { Text = "Unwire" };
            unwireButton.Click += OnUnwireButtonClicked;

            return new Control[] { null, wireButton, null, unwireButton, null };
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
                foreach (var output in outputParams)
                {
                    if (!input.Sources.Contains(output))
                    {
                        input.AddSource(output);
                    }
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
        #endregion

        #region Create Context Menu
        // undone: context menu
        ContextMenu CreateContextMenu()
        {
            var drawIconItem = new ButtonMenuItem { Text = "Draw Icon" };
            drawIconItem.Click += OnDrawIconMenuItemClicked;

            var wireDisplayItem = new ButtonMenuItem { Text = "Wire Display" };

            var contextMenu = new ContextMenu();
            contextMenu.Items.AddRange(new MenuItem[]{
                drawIconItem,
                new SeparatorMenuItem(),
                wireDisplayItem
            });

            return contextMenu;
        }

        void OnDrawIconMenuItemClicked(object sender, EventArgs e)
        {
            // Undone: OnDrawIconMenuItemClicked
            throw new NotImplementedException();

            //if (sender is not ButtonMenuItem menuItem)
            //{
            //    return;
            //}
            //foreach (var row in outputGridView.SelectedItems.Cast<ComponentData>())
            //{
            //    var _ = row.DrawIcon;
            //}
        }

        void OnConnectButtonClicked(object sender, EventArgs e)
        {
            throw new NotImplementedException();
        }
        #endregion

        // UNDONE: Button Events
        void OnUpdateButtonClicked(object sender, EventArgs e) => RefreshComponentData();

        #region Overrides
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (string.IsNullOrEmpty(_searchBox.Text)) RefreshComponentData();
        }
        #endregion
    }

    static class ConnectWire
    {
        internal static void ShowForm()
        {
            var doc = Instances.ActiveCanvas?.Document;
            if (doc == null)
            {
                MessageBox.Show(
                    "No active document found. Please open or create a new document to proceed.",
                    "Wire Tools",
                    MessageBoxButtons.OK,
                    MessageBoxType.Warning);

                return;
            }

            var form = new ConnectWireForm();
            form.Show();
        }
    }
}


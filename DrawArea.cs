using Eto.Drawing;
using Eto.Forms;
using Grasshopper;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Rhino;
using Rhino.Display;
using Rhino.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;


namespace WireTools
{
    sealed class RectData
    {
        internal RectangleF Rect { get; set; }
        internal RectangleF CircleRect { get; set; }
        internal bool IsMouseOver { get; set; } = false;
        internal bool IsSelected { get; set; } = false;

        internal RectData(RectangleF rect, RectangleF circleRect, bool isMouseOver, bool isSelected) 
        {
            Rect = rect; 
            CircleRect = circleRect;
            IsMouseOver = isMouseOver;
            IsSelected = isSelected;
        }
    }

    class DrawArea : Form
    {
        #region Fields & Properties

        // Data Properties
        IEnumerable<ComponentData> _items = Enumerable.Empty<ComponentData>();
        internal IEnumerable<ComponentData> Items
        {
            get => _items;
            set
            {
                if (value is not null)
                {
                    _items = value;
                }
            }
        }

        // Grasshopper Properties
        readonly GH_DocumentEditor _ghEditor = Instances.DocumentEditor;

        // Display Properties
        float _logicalPixelSize;

        // Eto Controls
        readonly Drawable _drawable = new();
        
        // Rect Colors
        static Color _rectColor = new();
        static readonly string[] _colors = new[] { "#90FF007F", "#90FF8008" };
        readonly Color[] _gradientColors = _colors.Select(s => Color.TryParse(s, out var c) ? c : default).ToArray();

        // Circle Colors & Pens
        static Color _circleColor = new();
        readonly Pen _selectedCirclePen = new(Colors.Yellow, 10)
        {
            DashStyle = DashStyles.Solid,
        };

        // Shape Properties
        List<RectData> _rects = new();

        // Floating Text Properties
        static PointF _textLocation = new();
        readonly Font _textFont = SystemFonts.ToolTip(10, FontDecoration.None);
        readonly Color _textColor = Colors.Black;

        // UI Properties
        bool _isButtonChecked = false;
        public bool IsButtonChecked
        {
            get => _isButtonChecked;
            set
            {
                _isButtonChecked = value;

                if (_isButtonChecked)
                {
                    CalculateDrawing();
                }
                else
                {
                    _rects.Clear();
                    _drawable?.Invalidate();
                }
            }
        }
        const double T = 0.8f; // period (sec/cycle)
        const double TimerInterval = 0.1f; // update interval (sec)
        double _phase = 0;
        readonly UITimer _animTimer = new() { Interval = TimerInterval };
        #endregion

        #region Constructor
        internal DrawArea()
        {
            // Drawable Properties
            _drawable.Paint += OnPaint;
            _drawable.MouseEnter += OnMouseEnter;
            _drawable.MouseLeave += OnMouseLeave;
            _drawable.MouseDown += OnMouseDown;
            _drawable.MouseDoubleClick += OnMouseDoubleClick;

            // Form Properties
            WindowStyle = WindowStyle.None;
            ShowInTaskbar = false;
            BackgroundColor = Colors.Transparent;
            Content = _drawable;

            // Initializing
            _logicalPixelSize = this.Screen.LogicalPixelSize;
            HookAnimationTimer();
            _animTimer.Start();
            HookGrasshopperVisibleChanged();
            HookGrasshopperLocationChanged();
            HookCanvasPaint();
            CalculateDrawing();
        }
        #endregion

        #region Overrides
        protected override void OnClosed(EventArgs e)
        {
            _animTimer.Stop();
            UnhookAnimationTimer();
            UnhookGrasshopperVisibleChanged();
            UnhookGrasshopperLocationChanged();
            UnhookCanvasPaint();

            base.OnClosed(e);
        }

        protected override void OnLogicalPixelSizeChanged(EventArgs e)
        {
            _logicalPixelSize = this.Screen.LogicalPixelSize;
            CalculateDrawing();

            base.OnShown(e);
        }
        #endregion

        #region Mouse Event Handler
        void OnMouseEnter(object sender, MouseEventArgs e)
        {
            var rects = _rects
                .Where(item => item.CircleRect.Contains(e.Location))
                .FirstOrDefault();

            if (rects == default) return;

            // Change Cirlce States
            SetMouseOverCircleStates(_rects.IndexOf(rects), true);

            // Change Floating Text
            _textLocation = rects.CircleRect.MiddleBottom;
        }

        void OnMouseLeave(object sender, MouseEventArgs e)
        {
            // Change Circle States
            ResetMouseOverCircleStates();

            // Change Floating Text
            _textLocation = new();
        }

        void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Buttons == MouseButtons.Primary)
            {
                var rects = _rects
                    .Where(item => item.CircleRect.Contains(e.Location))
                    .FirstOrDefault();

                if (rects == default)
                {
                    ResetIsSelected();
                    return;
                }

                e.Handled = true;

                var index = _rects.IndexOf(rects);
                SetIsSelected(index, !_rects[index].IsSelected);
            }
        }

        void OnMouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Buttons == MouseButtons.Primary)
            {
                var rects = _rects
                    .Where(item => item.IsSelected)
                    .Select(item => item.CircleRect)
                    .ToList();

                if (rects.Count == 0) return;

                e.Handled = true;

                var rect = rects.Aggregate(RectangleF.Union);

                if (Instances.ActiveCanvas is GH_Canvas canvas)
                {
                    var location = rect.Location * _logicalPixelSize;
                    var size = rect.Size * _logicalPixelSize;
                    var rectangle = new Rectangle(new Point(location), new Size(size));

                    var targetBox = canvas.Viewport.UnprojectRectangle(rectangle.ToSD());

                    var namedView = new GH_NamedView
                    {
                        Point = new PointF(
                                targetBox.X + 0.5f * targetBox.Width,
                                targetBox.Y + 0.5f * targetBox.Height
                                ).ToSD(),
                        Type = GH_NamedViewType.center,
                        Zoom = new[] {
                            1.5f,
                            canvas.Viewport.Width / targetBox.Width,
                            canvas.Viewport.Height / targetBox.Height
                        }.Min()
                    };

                    namedView?.SetToViewport(canvas, 20);
                }

                ResetIsSelected();
            }
        }
        #endregion

        #region Paint event handler
        void OnPaint(object sender, PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.AntiAlias = true;

            using Pen circlePen = new(_circleColor, 5)
            {
                DashStyle = DashStyles.Dash,
                LineCap = PenLineCap.Round
            };

            foreach (var rect in _rects)
            {
                if (!graphics.IsVisible(rect.Rect)) continue;

                // Draw Rectangle
                if (Instances.ActiveCanvas is GH_Canvas canvas)
                {
                    var factor = canvas.Viewport.Zoom;
                    using var rectPath = new GraphicsPath();
                    var r = rect.Rect;
                    r.Inflate(-0.3f * factor, -0.3f * factor);
                    using var outerPath = GraphicsPath.GetRoundRect(r, 1.6f * factor);
                    r.Inflate(-4f * factor, -4f * factor);
                    using var innerPath = GraphicsPath.GetRoundRect(r, 3f * factor);
                    rectPath.AddPath(outerPath);
                    rectPath.AddPath(innerPath);
                    graphics.FillPath(_rectColor, rectPath);
                }

                // Draw Circle
                var pen = rect.IsMouseOver || rect.IsSelected ? _selectedCirclePen : circlePen;
                graphics.DrawArc(pen, rect.CircleRect, 0, 360);

                // Draw Floating Text
                if (_textLocation != default)
                {
                    graphics.DrawText(_textFont, _textColor, _textLocation, "Double-Click to Zoom!");
                }
            }
        }
        #endregion

        #region Animation Timer Hook
        void HookAnimationTimer() => _animTimer.Elapsed += OnAnimationElapsed;
        void UnhookAnimationTimer() => _animTimer.Elapsed -= OnAnimationElapsed;
        void OnAnimationElapsed(object sender, EventArgs e)
        {
            if (!Visible) return;

            // Change gradient color
            _phase = (_phase + Math.PI * TimerInterval / T) % (2 * Math.PI);
            var factor = (float)(0.5 * (Math.Sin(_phase) + 1));
            _rectColor = Color.Blend(_gradientColors[0], _gradientColors[1], factor);

            // Update drawable
            _drawable.Invalidate();
        }
        #endregion

        #region GH Windows Visible Changed Event Hook
        void HookGrasshopperVisibleChanged() => _ghEditor.VisibleChanged += OnEditorVisibleChanged;
        void UnhookGrasshopperVisibleChanged() => _ghEditor.VisibleChanged -= OnEditorVisibleChanged;
        void OnEditorVisibleChanged(object s, EventArgs e) => Visible = _ghEditor.Visible;
        #endregion

        #region GH Widows Location Changed Event Hook
        void HookGrasshopperLocationChanged() => _ghEditor.LocationChanged += OnLocationChanged;
        void UnhookGrasshopperLocationChanged() => _ghEditor.LocationChanged -= OnLocationChanged;
        void OnLocationChanged(object sender, EventArgs e) => CalculateCanvasPaintBounds();
        #endregion

        #region Canvas Paint Events Hook
        void HookCanvasPaint()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                canvas.CanvasPostPaintObjects += OnCanvasPostPaintObjects;
            }
        }

        void UnhookCanvasPaint()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                canvas.CanvasPostPaintObjects -= OnCanvasPostPaintObjects;
            }
        }

        void OnCanvasPostPaintObjects(GH_Canvas canvas) => CalculateDrawing();
        #endregion

        #region Calculate rectangles
        void CalculateDrawing()
        {
            if (IsButtonChecked)
            {
                DrawArea.CalculateCircleColorByZoom();
                CalculateCanvasPaintBounds();
                CalculateRectangleFs();

                _drawable?.Invalidate();
            }
        }

        static void CalculateCircleColorByZoom()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                var zoomFactor = canvas.Viewport.ZoomInverse;
                if (zoomFactor >= 1)
                {
                    _circleColor = new Color(_circleColor, 1.0f);
                    return;
                }
                _circleColor = new Color(_circleColor, 0.5f * zoomFactor);
            }
        }

        void CalculateCanvasPaintBounds()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                var canvasWindow = canvas.ToEtoWindow();
                Bounds = canvasWindow.Bounds;
            }
        }

        void CalculateRectangleFs()
        {
            if (Instances.ActiveCanvas is GH_Canvas canvas)
            {
                var region = canvas.Viewport.VisibleRegion;
                RectangleF visibleRegion = new(region.Location.ToEto(), region.Size.ToEto());
                var factor = canvas.Viewport.ZoomInverse;

                _rects = Items?
                    .Select(data => data.Bounds)
                    .Where(bounds => visibleRegion.Intersects(bounds))
                    .Select(bounds =>
                    {
                        var boundsSD = Rectangle.Ceiling(bounds).ToSD();
                        var rectOnControl = canvas.Viewport.ProjectRectangle(boundsSD);

                        var location = rectOnControl.Location.ToEto() / _logicalPixelSize;
                        var size = rectOnControl.Size.ToEto() / _logicalPixelSize;

                        RectangleF rectF = new(location, size);

                        var side = Math.Max(size.Width, size.Height);
                        var squareSide = Math.Max(side, side * factor);
                        var squareRect = RectangleF.FromCenter(rectF.Center, new SizeF(squareSide, squareSide));
                        squareRect.Inflate(side / 8, side / 8);

                        return new RectData(rectF, squareRect, false, false);
                    }).ToList();
            }
        }
        #endregion

        #region Set/Reset Circle States
        void SetMouseOverCircleStates(int index, bool value)
        {
            if (index < 0 || _rects.Count == 0) return;

            _rects[index].IsMouseOver = value;
        }

        void ResetMouseOverCircleStates()
        {
            if (_rects.Count == 0) return;

            foreach (var rect in _rects) rect.IsMouseOver= false;
        }

        void SetIsSelected(int index, bool value)
        {
            if (index < 0 || _rects.Count == 0) return;

            _rects[index].IsSelected = value;
        }

        void ResetIsSelected()
        {
            if (_rects.Count == 0) return;

            foreach (var rect in _rects) rect.IsSelected = false;
        }
        #endregion
    }
}
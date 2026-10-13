using Eto.Forms;
using Eto.Drawing;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Rhino.Geometry;
using Rhino.UI;
using System;
using System.Collections.Generic;
using System.Linq;


namespace WireTools
{
    record ComponentData(IGH_DocumentObject GhObject)
    {
        internal string Name => GhObject.Name;
        
        internal string NickName
        {
            get => GhObject.NickName;
            set
            {
                if (GhObject.NickName != value)
                {
                    GhObject.NickName = value;
                    CanvasRedraw.Redraw();
                }
            }
        }
        internal string Groups => GhGroupData.CachedData?.TryGetValue(GhObject.InstanceGuid, out var groupNames) == true ? groupNames : string.Empty;
        
        internal Image Icon => GhObject.Icon_24x24.ToEto().WithSize(15, 15);
        
        internal Guid InstanceGuid => GhObject.InstanceGuid;
        
        internal bool IsComponent => GhObject is IGH_Component;
        
        internal bool IsParam => GhObject is IGH_Param;
        
        internal GH_ComponentParamServer Params =>
            GhObject is IGH_Component comp ? comp.Params : null;
        
        internal RectangleF Bounds => new(
                         GhObject.Attributes.Bounds.X,
                         GhObject.Attributes.Bounds.Y,
                         GhObject.Attributes.Bounds.Width,
                         GhObject.Attributes.Bounds.Height);
        internal string DrawIcon
        {
            get => DrawIconOptions[(int)GhObject.IconDisplayMode];
            set
            {
                GhObject.IconDisplayMode = (GH_IconDisplayMode)Array.IndexOf(DrawIconOptions, value);
                CanvasRedraw.Redraw();
            }
        }

        internal string WireDisplay
        {
            get => WireDisplayOptions[GhObject is IGH_Param param ? (int)param.WireDisplay : 0];
            set
            {
                if (GhObject is IGH_Param param)
                {
                    param.WireDisplay = (GH_ParamWireDisplay)Array.IndexOf(WireDisplayOptions, value);
                    CanvasRedraw.Redraw();
                }
            }
        }

        internal static readonly string[] DrawIconOptions = { "Icon", "UseAppSetting", "Text" };

        internal static readonly string[] WireDisplayOptions = { "Default", "Faint", "Hidden" };

    }

    static class GhGroupData
    {
        internal static Dictionary<Guid, string> CachedData { get; set; }
        
        static Dictionary<Guid, string> GetGroupNamesByComponent()
        {
            var ghDoc = (Instances.ActiveCanvas?.Document) ?? throw new ArgumentException("No grasshopper document");
            
            return ghDoc.Objects
                .OfType<GH_Group>()
                .SelectMany(g => g.ObjectIDs
                                .Where(id => ghDoc.FindObject(id, true) is IGH_Component or IGH_Param)
                                .Select(id => new { Id = id, Name = g.NickName }))
                .GroupBy(x => x.Id)
                .ToDictionary(g => g.Key, g => String.Join("-", g.Select(i => i.Name)));
        }

        static GhGroupData()
        {
            CachedData = GetGroupNamesByComponent();
        }

        internal static void Update()
        {
            CachedData.Clear();
            CachedData = GetGroupNamesByComponent();
        }
    }

    static class CanvasRedraw
    {
        internal static void Redraw()
        {
            var canvas = Instances.ActiveCanvas;
            canvas.Invalidate();
        }
    }

}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace WireTools
{
    static class ColumnHeaders
    {
        public static (int Enum, string Text) Icon => (0, "");
        public static (int Enum, string Text) Name => (1, "Name");
        public static (int Enum, string Text) NickName => (2, "Nickname");
        public static (int Enum, string Text) Groups => (3, "Groups");
        public static (int Enum, string Text) DrawIcon => (4, "Draw Icon");
        public static (int Enum, string Text) WireDisplay => (5, "Wire Display");
    }
}

using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    public static partial class NativeObjectPxf
    {
        private static bool InstanceDefaults(XElement node, int kind)
        {
            switch (kind)
            {
                case 3: case 26: case 30: case 31: case 32: case 33: case 34: case 37:
                case 44: case 90: case 142:
                case 42: case 53: case 83: case 89: case 91: case 97: case 98: case 106:
                case 128: case 130: case 144: case 190: case 191: case 205: case 231:
                case 241: case 255: case 268: case 269:
                    break;
                default: return false;
            }
            PlacementDefaults(node);
            Set(node, 0, 3, 13, 14);
            switch (kind)
            {
                case 3:
                    Set(node, "", 22);
                    Set(node, -1, 24);
                    return true;
                case 26: case 269: Set(node, 1, 431); return true;
                case 144: return true;
                case 98:
                    Set(node, "0/0", 1781);
                    Set(node, 0, 1782);
                    return true;
                case 190:
                    Set(node, 1, 431, 2709);
                    Set(node, "0/0/0", 2701, 2702, 2703, 2704);
                    Set(node, 0, 2706, 2707, 2713, 2719);
                    Set(node, 10, 2714);
                    Set(node, "", 2715);
                    return true;
                case 191:
                    Set(node, 0, 2719);
                    Set(node, "1.79769313486232e+308/1.79769313486232e+308", 4015);
                    Set(node, "-1.79769313486232e+308/-1.79769313486232e+308", 4016);
                    return true;
                case 255: Set(node, System.Guid.Empty.ToString(), 700); return true;
                case 33: case 37: case 42: case 106: case 130: case 231: case 241:
                    Set(node, 0, 792, 793, 794, 1263);
                    if (kind == 37)
                    {
                        Set(node, 2, 688);
                        Set(node, 0, 691);
                    }
                    if (kind == 106)
                    {
                        Set(node, 0, 408, 1897, 4074);
                        Set(node, "", 1892);
                        Set(node, 1, 4073, 4076);
                    }
                    if (kind == 241) Set(node, 0, 3072);
                    return true;
            }
            Set(node, "L", 412, 413, 414, 415);
            Set(node, 0, 416);
            if (kind == 32 || kind == 34 || kind == 44 || kind == 142 || kind == 89 || kind == 91 || kind == 128 || kind == 268)
                Set(node, -10, 417);
            switch (kind)
            {
                case 30: case 83:
                    Set(node, "0/0", 501);
                    Set(node, 0, 503, 506);
                    Set(node, "", 511);
                    break;
                case 31:
                    Set(node, 0, 411);
                    Set(node, "0/0", 531, 532);
                    break;
                case 32:
                    Set(node, "0/0", 555, 556);
                    Set(node, 0, 553, 558);
                    Set(node, 1, 557);
                    Set(node, "6.28318530717959", 554);
                    break;
                case 44: case 34: Set(node, 0, 411, 623); break;
                case 53:
                    Set(node, "0/0", 501);
                    Set(node, 0, 503, 506, 772, 773, 774, 952, 953, 954, 955);
                    break;
                case 142: case 89: case 91: case 128: case 268:
                    Set(node, 0, 1653, 1654, 1655, 1656);
                    if (kind == 142) Set(node, "0/0", 1651, 1652);
                    if (kind == 89) Set(node, "0/0", 1651, 1652);
                    if (kind == 91)
                    {
                        Set(node, "", 1671, 1672);
                        Set(node, 1, 1673);
                        Set(node, 0, 1674, 1675);
                    }
                    if (kind == 128)
                    {
                        Set(node, 0, 2097, 2099, 4010);
                        Set(node, "", 2100);
                    }
                    break;
                case 97:
                    Set(node, 1, 1752);
                    Set(node, 0, 1762, 1765, 1771, 1772);
                    Set(node, "", 1770);
                    break;
                case 205:
                    Set(node, 0, 2126, 2127);
                    Set(node, "", 2129, 4045, 4046, 4047, 4048);
                    break;
            }
            return true;
        }
    }
}

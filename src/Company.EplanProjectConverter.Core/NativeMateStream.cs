using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Company.EplanProjectConverter.Core
{
    // Binary vectors stored on 3D functions. Reject unknown schema revisions.
    public static class NativeMateStream
    {
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidDataException("Неизвестная структура привязок 3D.");
        }

        public static string Decode(int code, byte[] bytes)
        {
            Require(bytes.Length >= 15 && (code == 4024 || code == 2581));
            try
            {
                using (var input = new BinaryReader(new MemoryStream(bytes, false)))
                {
                    int type = code == 4024 ? 5 : 13;
                    Require(input.ReadByte() == 17 && input.ReadByte() == (type == 5 ? 0 : 1));
                    Require(input.ReadByte() == (type == 5 ? 3 : 7) && input.ReadInt32() == 0);
                    Require(input.ReadInt32() == bytes.Length - 11);
                    int count = input.ReadInt32();
                    Require(count >= 0 && count <= bytes.Length / 150 && (type == 5 || count == 0));
                    var result = new StringBuilder(type == 5 ? "#,1,1{5,0,16," : "#,1,1{13,1,16,");
                    result.Append(count.ToString(Culture));
                    for (int i = 0; i < count; i++) ReadMate(input, result);
                    Require(input.BaseStream.Position == bytes.Length);
                    return result.Append('}').ToString();
                }
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException("Оборвано описание привязки 3D.", ex);
            }
        }

        private static void ReadMate(BinaryReader input, StringBuilder text)
        {
            Require(input.ReadByte() == 17);
            int version = input.ReadByte();
            int type = input.ReadByte() + 8;
            Require((type == 33 && version == 7) || (type == 35 && version == 8) || (type == 37 && version == 1));
            int extra = type == 35 ? 56 : (type == 37 ? 16 : 0);
            Require(input.ReadInt32() == (extra == 0 ? 1 : 6));
            Require(input.ReadByte() == (extra == 0 ? 0 : 7));
            int length = input.ReadInt32();
            if (extra > 0)
            {
                Require(input.ReadByte() == 0);
                int combined = input.ReadInt32();
                Require(combined - extra + 5 == length);
                length = combined;
            }
            long end = input.BaseStream.Position + length;
            Require(length >= 149 && end <= input.BaseStream.Length);
            text.Append('{').Append(type).Append(',').Append(version).Append(",16,")
                .Append(input.ReadUInt32().ToString(Culture)).Append(">,").Append(input.ReadInt32());
            text.Append(',').Append(Point(input));
            for (int i = 0; i < 9; i++) text.Append(',').Append(Number(input.ReadDouble()));
            text.Append(',').Append(input.ReadByte()).Append(',').Append(input.ReadUInt16());
            for (int i = 0; i < 3; i++) text.Append(',').Append(StringValue(input));
            text.Append(',').Append(input.ReadUInt16()).Append(',').Append(input.ReadByte());
            text.Append(',').Append(Point(input));
            text.Append(',').Append(input.ReadByte()).Append(',').Append(input.ReadUInt16());
            if (type == 37)
            {
                text.Append(">,").Append(Number(input.ReadDouble())).Append('/').Append(Number(input.ReadDouble()));
            }
            if (type == 35)
            {
                text.Append('>');
                for (int i = 0; i < 4; i++) text.Append(',').Append(Number(input.ReadDouble()));
                text.Append(',').Append(input.ReadInt32()).Append(',').Append(input.ReadInt32());
                text.Append(',').Append(Number(input.ReadDouble())).Append(',').Append(Number(input.ReadDouble()));
            }
            Require(input.BaseStream.Position == end);
            text.Append('}');
        }

        private static string Point(BinaryReader input)
        {
            return Number(input.ReadDouble()) + "/" + Number(input.ReadDouble()) + "/" + Number(input.ReadDouble());
        }

        internal static string Number(double value)
        {
            if (double.IsNaN(value)) throw new InvalidDataException("Некорректное число.");
            if (double.IsInfinity(value)) value = Math.Sign(value) * double.MaxValue;
            if (value == 0 && BitConverter.DoubleToInt64Bits(value) < 0) return "-0";
            return value.ToString("g15", Culture);
        }

        private static string StringValue(BinaryReader input)
        {
            int length = input.ReadInt32();
            if (length == 0) return "*";
            Require(length > 0 && length < 1048576);
            var bytes = input.ReadBytes(length * 2);
            Require(bytes.Length == length * 2 && input.ReadUInt16() == 0);
            string value = Utf16.GetString(bytes);
            if (value.IndexOfAny(new[] { ',', '{', '}', '>', '\\', '\0' }) >= 0)
                throw new InvalidDataException("Неизвестное экранирование строки 3D.");
            return value.Replace("*", "\\*");
        }
    }
}

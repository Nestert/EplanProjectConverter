using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Company.EplanProjectConverter.Core
{
    // Block stream 62491. Only the observed mesh, cuboid and image schemas are accepted.
    public sealed class NativeGeometryStream
    {
        private static readonly string[] ByteText = ByteStrings(false);
        private static readonly string[] SignedBytes = ByteStrings(true);
        private readonly BinaryReader _input;
        private readonly StringBuilder _text = new StringBuilder("#,1,1{");

        private NativeGeometryStream(BinaryReader input)
        {
            _input = input;
        }

        private static string[] ByteStrings(bool signed)
        {
            var values = new string[256];
            for (int i = 0; i < values.Length; i++) values[i] = (signed && i >= 128 ? i - 256 : i).ToString(CultureInfo.InvariantCulture);
            return values;
        }

        internal static string BoundaryRepresentation(byte[] data)
        {
            Require(data.Length != 0);
            var text = new StringBuilder(data.Length * 3);
            text.Append(SignedBytes[data[0]]);
            for (int i = 1; i < data.Length; i++) text.Append(';').Append(SignedBytes[data[i]]);
            return text.ToString();
        }

        public static string Decode(byte[] data)
        {
            try
            {
                using (var input = new BinaryReader(new MemoryStream(data, false)))
                {
                    var stream = new NativeGeometryStream(input);
                    stream.Read();
                    Require(stream.Remaining == 0);
                    return stream._text.Append('}').ToString();
                }
            }
            catch (EndOfStreamException error)
            {
                throw new InvalidDataException("Оборван блок геометрии.", error);
            }
        }

        private long Remaining { get { return _input.BaseStream.Length - _input.BaseStream.Position; } }

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidDataException("Неизвестная структура или неверная длина блока геометрии.");
        }

        private int Count(int stride)
        {
            int count = _input.ReadInt32();
            Require(count >= 0 && count * (long)stride <= Remaining);
            _text.Append(count);
            return count;
        }

        private void Read()
        {
            Require(_input.ReadByte() == 17);
            int version = _input.ReadByte();
            int type = _input.ReadByte();
            if (type == 0 && version == 2)
            {
                Require(_input.ReadInt32() == 0 && _input.ReadInt32() == Remaining);
                Require(_input.ReadByte() == 1);
                int imageType = _input.ReadInt16();
                Require(imageType == 1 || imageType == 2);
                _text.Append("1,2,16,1,").Append(imageType).Append(',');
                int length = Count(1);
                Require(length > 0 && length == Remaining);
                for (int i = 0; i < length; i++) _text.Append(',').Append(ByteText[_input.ReadByte()]);
                return;
            }

            bool mesh = type == 12 && version == 2;
            Require(mesh || (type == 13 && version == 5));
            Require(_input.ReadInt32() == 1 && _input.ReadByte() == 0);
            Require(_input.ReadInt32() == Remaining && _input.ReadInt32() == 1);
            _text.Append(mesh ? "20,2,16,1>" : "21,5,16,1>");
            if (_input.PeekChar() == 0)
            {
                Require(_input.ReadUInt64() == 0xfffe0000UL);
                _text.Append("{}");
            }
            else
            {
                Require(_input.ReadByte() == 17 && _input.ReadByte() == 3 && _input.ReadByte() == 10 &&
                    _input.ReadInt32() == 0 && _input.ReadInt32() == 8);
                _text.Append("{17,3,16,").Append(_input.ReadUInt32()).Append(",*}");
                Require(_input.ReadInt32() == 0);
            }
            Material();
            if (mesh) Mesh();
            else Cuboid();
        }

        private void Header(int code, int size)
        {
            Require(_input.ReadByte() == 17 && _input.ReadByte() == 0 && _input.ReadByte() == code);
            Require(_input.ReadInt32() == 0 && _input.ReadInt32() == size && size <= Remaining);
        }

        private void Material()
        {
            if (_input.PeekChar() == 0)
            {
                Require(_input.ReadUInt64() == 0xfffe0000UL);
                _text.Append("{}");
                return;
            }
            Header(8, 16);
            _text.Append("{15,0,16,").Append(_input.ReadUInt32()).Append(',');
            Number();
            _text.Append(',').Append(_input.ReadUInt32()).Append('}');
        }

        private void Number()
        {
            double value = _input.ReadDouble();
            Require(!double.IsNaN(value) && !double.IsInfinity(value));
            _text.Append(NativeMateStream.Number(value));
        }

        private void Triple(char separator)
        {
            Number();
            _text.Append(separator);
            Number();
            _text.Append(separator);
            Number();
        }

        private void Cuboid()
        {
            Header(5, 91);
            Header(1, 56);
            _text.Append("{10,0,16{3,0,16,");
            Triple('/');
            for (int i = 0; i < 4; i++)
            {
                _text.Append(',');
                Number();
            }
            _text.Append('}');
            Triple(',');
            Require(_input.ReadInt32() == 0);
            _text.Append("}0,");
            Points();
        }

        private void Points()
        {
            int count = Count(52);
            for (int i = 0; i < count; i++)
            {
                _text.Append(',');
                Triple('/');
                _text.Append(',');
                Triple(',');
                _text.Append(',').Append(_input.ReadUInt32());
            }
        }

        private void Indices(int stride)
        {
            _text.Append(',');
            int count = Count(4 * stride);
            for (int i = 0; i < count * stride; i++) _text.Append(',').Append(_input.ReadUInt32());
        }

        private void Mesh()
        {
            _text.Append(_input.ReadUInt32()).Append(',');
            int vertices = Count(24);
            for (int i = 0; i < vertices; i++)
            {
                _text.Append(',');
                Triple('/');
            }
            _text.Append(',');
            int normals = Count(24);
            for (int i = 0; i < normals; i++)
            {
                _text.Append(',');
                Triple(',');
            }
            _text.Append(',');
            int groups = Count(25);
            for (int i = 0; i < groups; i++)
            {
                Require(_input.ReadByte() == 84);
                _text.Append(",84,").Append(_input.ReadUInt32()).Append(',').Append(_input.ReadUInt32());
                Require(_input.ReadInt32() == 0);
                _text.Append(",*");
                Indices(6);
                Indices(6);
                _text.Append(',');
                int lines = Count(8);
                for (int j = 0; j < lines; j++)
                {
                    _text.Append(',').Append(_input.ReadUInt32());
                    Indices(1);
                }
            }
            _text.Append(',');
            Points();
            Indices(1);
        }
    }
}

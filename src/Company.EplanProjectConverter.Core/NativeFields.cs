using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Native attributes are little endian, unlike the key and slot header.
    internal sealed class NativeFields
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly byte[] _body;
        private readonly bool _fixedSymbolSlot;
        private int _offset = 8;

        internal NativeFields(NativeRecord record)
        {
            _body = record.Body;
            _fixedSymbolSlot = record.FixedSymbolSlot;
        }

        private int Take(int length)
        {
            if (length > _body.Length - _offset) throw new InvalidDataException("Неполное поле записи.");
            _offset += length;
            return _offset - length;
        }

        internal int Byte() { return _body[Take(1)]; }
        internal int Word() { return BitConverter.ToUInt16(_body, Take(2)); }
        internal int Integer() { return BitConverter.ToInt32(_body, Take(4)); }
        internal long Long() { return BitConverter.ToInt64(_body, Take(8)); }

        internal string Text()
        {
            int start = _offset;
            int end = Array.IndexOf(_body, (byte)0, start);
            if (end < 0) throw new InvalidDataException("Строка без признака конца.");
            _offset = end + 1;
            return Utf8.GetString(_body, start, end - start);
        }

        internal string Reference()
        {
            return Word().ToString(CultureInfo.InvariantCulture) + "/" + Integer().ToString(CultureInfo.InvariantCulture);
        }

        internal string Coordinate()
        {
            double number = BitConverter.ToDouble(_body, Take(8));
            if (double.IsNaN(number) || double.IsInfinity(number)) throw new InvalidDataException("Неверная координата.");
            return number.ToString("G15", CultureInfo.InvariantCulture);
        }

        internal string Point3D()
        {
            return Coordinate() + "/" + Coordinate() + "/" + Coordinate();
        }

        internal int VectorLength(int stride)
        {
            int bytes = Integer();
            int count = Integer();
            if (count < 0 || bytes != 4L + (long)count * stride || bytes - 4 > _body.Length - _offset)
                throw new InvalidDataException("Неверная длина массива.");
            return count;
        }

        internal int Position { get { return _offset; } }
        internal int Remaining { get { return _body.Length - _offset; } }

        internal byte[] Bytes(int count)
        {
            if (count < 0) throw new InvalidDataException("Отрицательная длина поля.");
            int start = Take(count);
            var bytes = new byte[count];
            Buffer.BlockCopy(_body, start, bytes, 0, count);
            return bytes;
        }

        internal int Next(bool allowVector = false, bool nested = false)
        {
            if (_offset == _body.Length) return 0;
            int code = Word();
            if (code == 65535 && nested) return 0;
            if (code == 0 && nested) throw new InvalidDataException("Оборвана вложенная запись.");
            if (code == 0 || code == 65535)
            {
                // Fixed-width slots in .sdb can retain bytes from the previous use after the terminator.
                if (_fixedSymbolSlot) return 0;
                while (_offset < _body.Length)
                    if (Byte() != 0) throw new InvalidDataException("Не разобран конец записи.");
                return 0;
            }
            if (allowVector && code >= 896 && code <= 911)
            {
                int field = (code - 896) * 256 + Byte();
                if (field == 0) throw new InvalidDataException("Нулевой номер массива.");
                return -field;
            }
            if (code <= 60000) throw new InvalidDataException("Неизвестный код атрибута.");
            return code - 60000;
        }

        internal static void Defaults(XElement item, object value, params int[] keys)
        {
            foreach (int key in keys) item.Add(new XAttribute("A" + key, value));
        }

        internal XElement Properties(int group)
        {
            var properties = new XElement("P" + group);
            int id;
            while ((id = Word()) != 65535)
            {
                int index = unchecked((short)Word());
                string key = "P" + id + (index == 0 ? "" : "_" + index);
                if (properties.Attribute(key) != null) throw new InvalidDataException("Повтор свойства " + key);
                properties.Add(new XAttribute(key, Text()));
            }
            return properties;
        }
    }
}

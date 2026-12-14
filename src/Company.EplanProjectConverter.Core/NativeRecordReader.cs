using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Read-only observations for database 18.0. No EPLAN files are created or modified.
    public sealed class NativeRecord
    {
        public int Id { get; internal set; }
        public int Kind { get; internal set; }
        public int Build { get; internal set; }
        internal int Slot { get; set; }
        internal bool FixedSymbolSlot { get; set; }
        internal byte[] Header { get; set; }
        public byte[] Body { get; internal set; }
    }

    public sealed class NativeRecordReader
    {
        private const int MaxSize = 64 * 1024 * 1024;

        private sealed class Layout
        {
            internal readonly int Capacity;
            internal readonly int TableId;

            internal Layout(int capacity, int tableId)
            {
                Capacity = capacity;
                TableId = tableId;
            }
        }

        // Only observed continuation keys are supported. A zero key forbids overflow.
        private static readonly Dictionary<string, Layout> Tables = new Dictionary<string, Layout>
        {
            { "Symbol/SymbolBib", new Layout(125, 15) },
            { "Symbol/Symbol", new Layout(800, 12) },
            { "Symbol/Variant", new Layout(600, 16) },
            { "Symbol/Instance", new Layout(100, 7) },
            { "Symbol/Block", new Layout(256, 31) },
            { "Setting", new Layout(190, 27) },
            { "Page", new Layout(1000, 6) },
            { "Function", new Layout(1000, 5) },
            { "Connection", new Layout(600, 8) },
            { "Instance", new Layout(150, 7) },
            { "Project", new Layout(4100, 1) },
            { "PlaceHolderText", new Layout(180, 19) },
            { "Block", new Layout(1024, 31) },
            { "Article", new Layout(1800, 14) },
            { "ArticleRef", new Layout(240, 4) },
            { "Form", new Layout(1200, 13) },
            { "Component", new Layout(1200, 33) },
            { "Potential", new Layout(400, 25) },
            { "PropertyView", new Layout(720, 32) },
            { "Location", new Layout(1000, 2) },
            { "IPoint", new Layout(340, 3) },
            { "Plc", new Layout(140, 34) },
            { "PlcIoEntries", new Layout(600, 30) },
            { "Layer", new Layout(180, 20) },
            { "Relation", new Layout(42, 0) },
            { "User", new Layout(400, 11) }
        };

        private sealed class Fragment
        {
            internal byte[] Data;
            internal int Offset;
            internal int Length;
        }

        private readonly Dictionary<long, Fragment> _fragments = new Dictionary<long, Fragment>();

        public NativeRecordReader(byte[] blobs, byte[] largeBlobs)
        {
            IndexFragments(blobs, 256);
            IndexFragments(largeBlobs, 32768);
        }

        internal static int Big(byte[] bytes, int offset, int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++) value = (value << 8) | bytes[offset + i];
            return value;
        }

        private static long Key(int table, int id, int sequence)
        {
            return ((long)table << 48) | ((long)(uint)id << 16) | (uint)sequence;
        }

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        private void IndexFragments(byte[] data, int size)
        {
            if (data.Length == 1 && data[0] == 0) return;
            Check(data.Length != 0 && data.Length % size == 0, "Неполная таблица продолжений.");
            for (int p = 0; p < data.Length; p += size)
            {
                if (data[p + size - 1] == 0) continue;
                Check(data[p + size - 1] == 10, "Неизвестная метка фрагмента.");
                long key = Key(Big(data, p, 2), Big(data, p + 2, 4), Big(data, p + 6, 2));
                Check(!_fragments.ContainsKey(key), "Дублированный фрагмент записи.");
                _fragments.Add(key, new Fragment { Data = data, Offset = p, Length = size - 12 });
            }
        }

        public IEnumerable<NativeRecord> Read(string table, byte[] index, byte[] data)
        {
            var rows = ReadSlots(table, index, data);
            return table == "Symbol/Instance" ? NativeSymbolIndex.Order(index, rows.ToArray()) : rows;
        }

        private IEnumerable<NativeRecord> ReadSlots(string table, byte[] index, byte[] data)
        {
            Layout layout;
            Check(Tables.TryGetValue(table, out layout), "Неизвестная таблица " + table);
            Check(index.Length >= 37 && index[0] == 0xfe && index[1] == 0x53, "Неизвестный формат индекса " + table);
            bool symbol = table.StartsWith("Symbol/", StringComparison.Ordinal);
            int width = Big(index, 12, 3);
            int slots = Big(index, 33, 4);
            if (slots == 0 && data.Length == 1 && data[0] == 0) yield break;
            int size = width + (symbol && (width + 1L) * slots == data.Length ? 1 : 5);
            int header = width - layout.Capacity;
            Check(header >= 26 && slots > 0 && (long)size * slots == data.Length, "Размер таблицы не совпадает с индексом " + table);
            var ids = new HashSet<int>();
            for (int p = 0; p < data.Length; p += size)
            {
                if (data[p + width] == 0) continue;
                Check(data[p + width] == 10, "Неизвестная метка записи " + table);
                int id = Big(data, p, 4);
                int kind = Big(data, p + 4, 2);
                Check(id > 0 && kind > 0 && ids.Add(id), "Неверный идентификатор " + table);
                int start = p + header;
                int mode = Big(data, start - 2, 2);
                byte[] body;
                if (mode == 65535)
                {
                    body = new byte[layout.Capacity];
                    Buffer.BlockCopy(data, start, body, 0, body.Length);
                }
                else if (mode == 3 && table == "Symbol/Instance")
                {
                    // Legacy .sdb stores a single uncompressed continuation. The byte
                    // at offset 10 is not the payload size. Text and doubles can span slots.
                    Fragment part;
                    Check(_fragments.TryGetValue(Key(layout.TableId, id, 0), out part) &&
                        part.Length == 244 && Big(part.Data, part.Offset + 8, 2) == 65535 &&
                        part.Data[part.Offset + 10] == 1 && !_fragments.ContainsKey(Key(layout.TableId, id, 1)),
                        "Неизвестное продолжение графики символа.");
                    body = new byte[layout.Capacity + part.Length];
                    Buffer.BlockCopy(data, start, body, 0, layout.Capacity);
                    Buffer.BlockCopy(part.Data, part.Offset + 11, body, layout.Capacity, part.Length);
                }
                else
                {
                    Check(mode == 1 || mode == 2, "Неизвестное кодирование " + table);
                    body = Inflate(data, start, mode, layout, id);
                }
                Check(body.Length >= 8 && BitConverter.ToUInt16(body, 0) == 60001 &&
                    BitConverter.ToUInt16(body, 2) == kind && BitConverter.ToInt32(body, 4) == id,
                    "Идентификатор содержимого не совпадает с записью " + table);
                var prefix = new byte[header];
                Buffer.BlockCopy(data, p, prefix, 0, header);
                yield return new NativeRecord
                {
                    Id = id, Kind = kind, Build = Big(data, p + 22, 2), Body = body, Header = prefix,
                    Slot = p / size + 1, FixedSymbolSlot = symbol && mode == 65535
                };
            }
        }

        private byte[] Inflate(byte[] data, int start, int mode, Layout layout, int id)
        {
            int capacity = BitConverter.ToInt32(data, start);
            int length = BitConverter.ToInt32(data, start + 4);
            int inline = layout.Capacity - 8;
            Check(length >= 6 && length <= MaxSize && capacity > 0 && capacity <= MaxSize &&
                (mode == 1 ? length > inline && layout.TableId != 0 : length <= inline),
                "Неизвестный размер сжатой записи.");
            var compressed = new byte[length];
            int used = Math.Min(inline, length);
            Buffer.BlockCopy(data, start + 8, compressed, 0, used);
            int count = 0;
            for (int n = 0; used < length; n++)
            {
                Fragment part;
                Check(_fragments.TryGetValue(Key(layout.TableId, id, n), out part), "Отсутствует фрагмент записи.");
                int total = Big(part.Data, part.Offset + 8, 2);
                if (n == 0) count = total;
                Check(count == total && n < count && (n + 1 == count) == (length - used <= part.Length),
                    "Нарушена последовательность фрагментов.");
                int bytes = Math.Min(part.Length, length - used);
                Buffer.BlockCopy(part.Data, part.Offset + 11, compressed, used, bytes);
                used += bytes;
            }
            Check(compressed[0] == 120 && (compressed[1] & 32) == 0 && Big(compressed, 0, 2) % 31 == 0,
                "Неверный заголовок zlib.");
            using (var input = new MemoryStream(compressed, 2, length - 6, false))
            using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[Math.Min(capacity, 8192)];
                uint a = 1, b = 0;
                int read;
                while ((read = inflater.Read(buffer, 0, buffer.Length)) != 0)
                {
                    Check(output.Length + read <= capacity, "Превышен объём записи.");
                    for (int i = 0; i < read; i++)
                    {
                        a = (a + buffer[i]) % 65521;
                        b = (b + a) % 65521;
                    }
                    output.Write(buffer, 0, read);
                }
                Check(((b << 16) | a) == (uint)Big(compressed, length - 4, 4), "Контрольная сумма записи не совпадает.");
                return output.ToArray();
            }
        }
    }
}

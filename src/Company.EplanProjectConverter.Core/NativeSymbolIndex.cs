using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Company.EplanProjectConverter.Core
{
    // The second key in a symbol Instance.eox orders drawing primitives within a variant.
    // Keys have a shared prefix. The high bit continues the same key without a new prefix.
    internal sealed class NativeSymbolIndex
    {
        private const int PageSize = 4096;
        private readonly byte[] _data;
        private readonly HashSet<int> _pages = new HashSet<int>();
        private readonly Dictionary<int, NativeRecord> _slots;
        private readonly List<NativeRecord> _ordered = new List<NativeRecord>();
        private int _parent, _ordinal;

        private NativeSymbolIndex(byte[] index, NativeRecord[] rows)
        {
            _data = index;
            _slots = rows.ToDictionary(r => r.Slot);
        }

        internal static IEnumerable<NativeRecord> Order(byte[] index, NativeRecord[] rows)
        {
            if (rows.Length == 0) return rows;
            if (index.Length < 4 * PageSize || index.Length % PageSize != 0 ||
                NativeRecordReader.Big(index, 6, 2) != PageSize - 1 ||
                NativeRecordReader.Big(index, PageSize + 20, 4) != 4)
                throw new InvalidDataException("Неизвестная структура индекса графики символов.");

            // Older and newer libraries share the root position, but differ in height.
            // Accept only a complete traversal with every live slot and parent verified.
            for (int height = 0; height <= 3; height++)
            {
                var tree = new NativeSymbolIndex(index, rows);
                if (tree.Visit(4, height) && tree._slots.Count == 0) return tree._ordered;
            }
            throw new InvalidDataException("Нарушен порядок или состав графики символов.");
        }

        private bool Visit(int page, int height)
        {
            if (page < 4 || page > _data.Length / PageSize || !_pages.Add(page)) return false;
            int start = (page - 1) * PageSize;
            int end = start + NativeRecordReader.Big(_data, start, 2);
            if (end > start + PageSize || end < start + 17) return false;
            var key = new byte[6];
            bool repeat = false, first = true;
            int position = start + 2;
            while (position < end)
            {
                if (!repeat)
                {
                    int shared = _data[position++];
                    if (shared > 6 || (first && shared != 0) || position + 6 - shared > end) return false;
                    Buffer.BlockCopy(_data, position, key, shared, 6 - shared);
                    position += 6 - shared;
                    first = false;
                }
                if (position + 8 > end) return false;
                int ordinal = NativeRecordReader.Big(_data, position, 4);
                int link = NativeRecordReader.Big(_data, position + 4, 4);
                position += 8;
                repeat = link < 0;
                int slot = link & int.MaxValue;
                if (height != 0)
                {
                    if (!Visit(slot, height - 1)) return false;
                    continue;
                }
                NativeRecord row;
                int parent = NativeRecordReader.Big(key, 2, 4);
                if (parent < _parent || (parent == _parent && ordinal <= _ordinal) ||
                    !_slots.TryGetValue(slot, out row) || row.Header.Length != 33) return false;
                for (int i = 0; i < key.Length; i++)
                    if (row.Header[24 + i] != key[i]) return false;
                _parent = parent;
                _ordinal = ordinal;
                _slots.Remove(slot);
                _ordered.Add(row);
            }
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Company.EplanProjectConverter.Core
{
    public static class SnapshotComparer
    {
        public static List<string> IncompleteSections(ProjectSnapshot snapshot)
        {
            return Compare(snapshot, snapshot);
        }

        public static List<string> Compare(ProjectSnapshot source, ProjectSnapshot candidate)
        {
            var result = new List<string>();
            if (source == null || candidate == null)
            {
                result.Add("Отсутствует снимок проекта.");
                return result;
            }
            foreach (var section in ProjectSnapshot.Sections)
            {
                string error;
                if (source.Errors.TryGetValue(section, out error))
                    result.Add("Исходный проект. Не проверен раздел «" + Title(section) + "» (" + error + ").");
                if (!ReferenceEquals(source, candidate) && candidate.Errors.TryGetValue(section, out error))
                    result.Add("Результат. Не проверен раздел «" + Title(section) + "» (" + error + ").");
            }
            // A partial scan cannot establish which objects were lost.
            if (result.Count > 0 || ReferenceEquals(source, candidate)) return result;
            var delta = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in source.Rows) Count(delta, row, 1);
            foreach (var row in candidate.Rows) Count(delta, row, -1);
            var differences = delta.Where(pair => pair.Value != 0).OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList();
            foreach (var pair in differences.Take(100))
            {
                result.Add((pair.Value > 0 ? "Утрачено или изменено " : "Добавлено или изменено ") +
                    Math.Abs(pair.Value) + " × " + pair.Key.Substring(0, pair.Key.IndexOf('\t')));
            }
            if (differences.Count > 100) result.Add("Других отличий " + (differences.Count - 100) + ".");
            return result;
        }

        private static string Title(SnapshotSection section)
        {
            switch (section)
            {
                case SnapshotSection.Project: return "Свойства проекта";
                case SnapshotSection.Pages: return "Страницы, отчёты и графика";
                case SnapshotSection.Functions: return "Функции и выводы";
                case SnapshotSection.Terminals: return "Клеммы и перемычки";
                case SnapshotSection.Connections: return "Соединения";
                case SnapshotSection.Articles: return "Изделия";
                case SnapshotSection.MasterData: return "Основные данные и слои";
                case SnapshotSection.Layout3D: return "Размещение 3D";
                case SnapshotSection.Documents: return "DOC";
                case SnapshotSection.Images: return "Images";
                default: return section.ToString();
            }
        }

        private static void Count(Dictionary<string, int> delta, string row, int change)
        {
            int value;
            delta.TryGetValue(row, out value);
            delta[row] = value + change;
        }
    }
}

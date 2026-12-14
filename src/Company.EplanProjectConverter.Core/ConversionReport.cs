using System;
using System.Linq;
using System.Net;
using System.Text;

namespace Company.EplanProjectConverter.Core
{
    public static class ConversionReport
    {
        private static void SourceViews(StringBuilder html, ViewSourceIssue[] issues)
        {
            if (issues == null || issues.Length == 0) return;
            html.Append("<h2>Модельные виды исходного архива</h2><p>Ссылок — ").Append(issues.Length)
                .Append(", разных соединений — ").Append(issues.Select(i => i.Connection).Distinct().Count())
                .Append(". Объекты соединений отсутствуют уже в исходной копии. Номера объектов относятся к источнику.</p>")
                .Append("<p>Сравните указанные виды с исходными чертежами. Обновляйте виды только на отдельной копии.</p>");
            const int limit = 500;
            if (issues.Length > limit)
                html.Append("<p>Показаны первые ").Append(limit).Append(" ссылок по убыванию числа ссылок на листе.</p>");
            int remaining = limit;
            foreach (var page in issues.GroupBy(i => i.PageId).OrderByDescending(g => g.Count()))
            {
                html.Append("<h3>").Append(WebUtility.HtmlEncode(page.First().PageLabel))
                    .Append(" · Ссылок — ").Append(page.Count()).Append("</h3>")
                    .Append("<table><thead><tr><th>Вид или родитель</th><th>Деталь вида</th><th>Нет соединения</th></tr></thead><tbody>");
                foreach (var row in page.OrderBy(i => i.Parent, StringComparer.Ordinal).ThenBy(i => i.Part, StringComparer.Ordinal))
                {
                    html.Append("<tr><td>").Append(WebUtility.HtmlEncode(row.Parent))
                        .Append("</td><td>").Append(WebUtility.HtmlEncode(row.Part))
                        .Append("</td><td>").Append(WebUtility.HtmlEncode(row.Connection)).Append("</td></tr>");
                    if (--remaining == 0) break;
                }
                html.Append("</tbody></table>");
                if (remaining == 0) break;
            }
        }

        public static string Html(ConversionRequest request, ConversionResult result)
        {
            var html = new StringBuilder("<!doctype html><html lang=\"ru\"><meta charset=\"utf-8\"><title>Конвертация проекта EPLAN</title>");
            html.Append("<style>body{font:16px Segoe UI,sans-serif;max-width:960px;margin:3em auto;color:#202b37}h1{font-size:24px}li{padding:.3em;overflow-wrap:anywhere}p,h3,td{overflow-wrap:anywhere}table{border-collapse:collapse;width:100%;table-layout:fixed}th,td{text-align:left;padding:.4em;border-bottom:1px solid #ccd9df}th{background:#edf5f7}h3{break-after:avoid}tr{break-inside:avoid}</style><body>");
            string title = request.PrepareTransfer ? "Подготовка для передачи · EPLAN " + request.SourceVersion :
                (request.Offline ? "Автономный импорт · EPLAN " : (request.TransferInput || request.Direct) ? "Импорт EPJ · EPLAN " : "Обновление EPLAN ") + request.SourceVersion + " → " + request.TargetVersion;
            html.Append("<h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1><p>")
                .Append(WebUtility.HtmlEncode(request.SourcePath)).Append("</p><h2>")
                .Append(WebUtility.HtmlEncode(result.Status)).Append("</h2><p>")
                .Append(WebUtility.HtmlEncode(result.Message)).Append("</p><p>")
                .Append(WebUtility.HtmlEncode(result.ArchivePath)).Append("</p>");
            if (result.Differences != null && result.Differences.Count > 0)
            {
                html.Append("<h2>Расхождения и непроверенные данные</h2><ul>");
                foreach (var line in result.Differences)
                    html.Append("<li>").Append(WebUtility.HtmlEncode(line)).Append("</li>");
                html.Append("</ul>");
            }
            if (request.Offline && result.RoutePointIssues != null && result.RoutePointIssues.Length > 0)
            {
                html.Append("<h2>Привязки точек 3D</h2><p>Концов соединений для проверки — ")
                    .Append(result.RoutePointIssues.Length)
                    .Append(". У размещения есть точки подключения, но API EPLAN 2023 не возвращает выбранную точку соединения. ")
                    .Append("Такое возможно и в исходной модели. Сравните указанные концы с оригиналом перед трассировкой.</p>");
                if (result.RoutePointIssues.Length > 500) html.Append("<p>Показаны первые 500. Локальные точки идут первыми.</p>");
                html.Append("<ul>");
                foreach (var issue in result.RoutePointIssues.Take(500))
                    html.Append("<li>").Append(WebUtility.HtmlEncode(issue)).Append("</li>");
                html.Append("</ul>");
            }
            if (request.Offline) SourceViews(html, result.ViewIssues);
            return html.Append("</body></html>").ToString();
        }
    }
}

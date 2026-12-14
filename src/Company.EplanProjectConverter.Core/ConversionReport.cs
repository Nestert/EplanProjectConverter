using System;
using System.Net;
using System.Text;

namespace Company.EplanProjectConverter.Core
{
    public static class ConversionReport
    {
        public static string Html(ConversionRequest request, ConversionResult result)
        {
            var html = new StringBuilder("<!doctype html><html lang=\"ru\"><meta charset=\"utf-8\"><title>Конвертация проекта EPLAN</title>");
            html.Append("<style>body{font:16px Segoe UI,sans-serif;max-width:960px;margin:3em auto;color:#202b37}h1{font-size:24px}li{padding:.3em;overflow-wrap:anywhere}p{overflow-wrap:anywhere}</style><body>");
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
            return html.Append("</body></html>").ToString();
        }
    }
}

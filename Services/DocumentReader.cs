using System;
using System.IO;
using System.Linq;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace SesOku.Services
{
    public static class DocumentReader
    {
        public static string Read(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".pdf":
                    var sb = new StringBuilder();
                    using (var pdf = PdfDocument.Open(path))
                        foreach (var page in pdf.GetPages())
                            sb.AppendLine(ContentOrderTextExtractor.GetText(page));
                    return sb.ToString();
                case ".docx":
                    using (var doc = WordprocessingDocument.Open(path, false))
                    {
                        var body = doc.MainDocumentPart?.Document?.Body;
                        if (body == null) return "";
                        return string.Join("\n", body.Descendants<Paragraph>().Select(p => p.InnerText));
                    }
                case ".txt":
                case ".md":
                    return File.ReadAllText(path);
                default:
                    throw new NotSupportedException("Desteklenmeyen dosya: " + Path.GetExtension(path));
            }
        }
    }
}

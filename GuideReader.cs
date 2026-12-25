using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace SaveManager
{
    internal static class GuideReader
    {
        internal const int MaxCharacters = 2000000;
        const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        const string StrictWordNamespace = "http://purl.oclc.org/ooxml/wordprocessingml/main";

        internal static string Read(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new InvalidDataException("请先选择攻略文件。");
            var ext = Path.GetExtension(path).ToLowerInvariant();
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            int limit = ext == ".pdf" ? 64 : ext == ".docx" ? 32 : 8;
            if (file.Length > limit * 1024L * 1024L)
                throw new InvalidDataException($"攻略超过 {limit} MB，请分章节导入。");
            string text;
            switch (ext)
            {
                case ".pdf":
                    PdfResources.Register();
                    try { text = PdfText.Read(file); }
                    catch (InvalidDataException) { throw; }
                    catch (Exception ex) when (!(ex is OutOfMemoryException))
                    {
                        throw new InvalidDataException("无法提取 PDF 文字。请检查文件是否完整或需要密码，也可以导出为 TXT 再导入。",ex);
                    }
                    break;
                case ".docx": text = ReadDocument(file); break;
                case ".txt": case ".md": case ".markdown": text = ReadPlain(file); break;
                case ".htm": case ".html": text = ReadHtml(ReadPlain(file)); break;
                default: throw new InvalidDataException("支持 TXT、Markdown、HTML、DOCX 和可提取文字的 PDF 文件。");
            }
            if (text.Length > MaxCharacters) throw TooLong();
            text = text.Replace("\r\n","\n").Replace('\r','\n').Replace('\u00A0',' ').Replace('\u2028','\n').Replace('\u2029','\n').Replace("\u200B","").Replace("\uFEFF","").Trim();
            if (text.Length == 0 || !text.Any(Char.IsLetterOrDigit))
                throw new InvalidDataException(ext == ".pdf" ? "这份 PDF 没有可识别的文字。暂不支持纯图片或扫描版攻略。" : "没有提取到可用的攻略文字。");
            return text;
        }
        internal static InvalidDataException TooLong() => new InvalidDataException("攻略超过 200 万字，请分章节导入。");

        static string ReadPlain(Stream file)
        {
            byte[] data = new byte[checked((int)file.Length)];
            for (int position=0;position<data.Length;)
            {
                var count = file.Read(data,position,data.Length-position);
                if (count == 0) throw new EndOfStreamException("读取期间文件发生变化，请重新选择。");
                position += count;
            }
            bool Prefix(params byte[] header) => data.Take(header.Length).SequenceEqual(header);
            Encoding codec = null;
            if (Prefix(0xff,0xfe,0,0)) codec = new UTF32Encoding(false,true,true);
            else if (Prefix(0,0,0xfe,0xff)) codec = new UTF32Encoding(true,true,true);
            else if (Prefix(0xff,0xfe)) codec = new UnicodeEncoding(false,true,true);
            else if (Prefix(0xfe,0xff)) codec = new UnicodeEncoding(true,true,true);
            else if (Prefix(0xef,0xbb,0xbf)) codec = new UTF8Encoding(true,true);
            string text;
            try
            {
                try { text = (codec ?? new UTF8Encoding(false,true)).GetString(data); }
                catch (DecoderFallbackException) when (codec==null)
                {
                    text = Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback).GetString(data);
                }
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException("无法识别文本编码，请另存为 UTF-8 文本后重试。",ex);
            }
            if (text.IndexOf('\0')>=0 || text.Any(c=> Char.IsControl(c) && !Char.IsWhiteSpace(c)))
                throw new InvalidDataException("文件中包含二进制数据，请选择可读文本，或另存为 UTF-8。");
            return text;
        }
        static string ReadHtml(string text)
        {
            // No browser, resource loading, style evaluation or scripting.
            string Strip(string value,string pattern,string replacement) =>
                Regex.Replace(value,pattern,replacement, RegexOptions.Singleline|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            try
            {
                text = Strip(text,@"<!--.*?(?:-->|$)|<(script|style|head|template|noscript)\b[^>]*>.*?(?:</\1\s*>|$)","");
                text = Strip(text,@"</(?:td|th)\s*>\s*<(?:td|th)\b[^>]*>","\t");
                text = Strip(text,@"</?(?:br|p|h[1-6]|tr|div|li|ul|ol|hr|section|article|pre)\b[^>]*>","\n");
                text = Strip(text,@"</(?:td|th)\b[^>]*>","\t");
                text = WebUtility.HtmlDecode(Strip(text,@"</?[a-z!][^>]*>",""));
                return Strip(text,@"[\t ]*\n(?:[ \t\r]*\n)*","\n");
            }
            catch (RegexMatchTimeoutException ex)
            {
                throw new InvalidDataException("HTML 结构过于复杂，请导出为纯文本再试。",ex);
            }
        }
        static string ReadDocument(Stream file)
        {
            try
            {
                using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
                var body=zip.GetEntry("word/document.xml");
                if (body==null || body.Length>32L*1024*1024) throw new InvalidDataException("DOCX 缺少正文或正文过大。");
                using var stream=body.Open();
                using var reader=XmlReader.Create(stream,new XmlReaderSettings
                {
                    XmlResolver=null, DtdProcessing=DtdProcessing.Prohibit,
                    MaxCharactersInDocument=32L*1024*1024, IgnoreComments=true
                });
                var result=new StringBuilder();
                bool literal=false;
                int cells=0;
                while (reader.Read())
                {
                    if (literal && (reader.NodeType==XmlNodeType.Text || reader.NodeType==XmlNodeType.SignificantWhitespace || reader.NodeType==XmlNodeType.CDATA))
                        result.Append(reader.Value);
                    if (reader.NamespaceURI==WordNamespace || reader.NamespaceURI==StrictWordNamespace)
                    {
                        bool open=reader.NodeType==XmlNodeType.Element;
                        bool close=reader.NodeType==XmlNodeType.EndElement;
                        if (reader.LocalName=="tc" && open && !reader.IsEmptyElement) cells++;
                        if (reader.LocalName=="tc" && close)
                        {
                            cells--;
                            if(result.Length>0 && result[result.Length-1]==' ') result.Length--;
                            result.Append('\t');
                        }
                        if (reader.LocalName=="tr" && close) result.Append('\n');
                        if (reader.LocalName=="t") literal=open && !reader.IsEmptyElement;
                        if ((open && (reader.LocalName=="br" || reader.LocalName=="cr")) || (close && reader.LocalName=="p"))
                            result.Append(cells==0 ? '\n' : ' ');
                        if (open && reader.LocalName=="tab") result.Append('\t');
                    }
                    if (result.Length > MaxCharacters) throw TooLong();
                }
                return result.ToString();
            }
            catch(XmlException ex) { throw new InvalidDataException("DOCX 文档格式无效，请导出为纯文本重试。",ex); }
        }
    }

    // This archive is embedded in the application at build time.
    // No assembly is ever taken from the selected guide or its directory.
    static class PdfResources
    {
        static readonly object Gate=new object();
        static readonly Dictionary<string,Assembly> Cache=new Dictionary<string,Assembly>(StringComparer.OrdinalIgnoreCase);
        static bool registered;
        internal static void Register()
        {
            lock (Gate)
            {
                if (registered) return;
                AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
                registered=true;
            }
        }
        static Assembly Resolve(object sender,ResolveEventArgs e)
        {
            var owner=typeof(PdfResources).Assembly;
            var name=new AssemblyName(e.Name).Name;
            lock (Gate)
            {
                if (e.RequestingAssembly!=null && e.RequestingAssembly!=owner && !Cache.ContainsValue(e.RequestingAssembly)) return null;
                if (Cache.TryGetValue(name,out var resolved)) return resolved;
                using var stream=owner.GetManifestResourceStream("Guide.PdfReader.zip");
                if (stream==null) return null;
                using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
                var item=zip.GetEntry(name+".dll");
                if(item==null)return null;
                using var content=item.Open();
                using var copy=new MemoryStream();
                content.CopyTo(copy);
                return Cache[name]=Assembly.Load(copy.ToArray());
            }
        }
    }

    static class PdfText
    {
        // Do not resolve any PdfPig references until the resource loader is ready.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Read(Stream file)
        {
            var result=new StringBuilder();
            using var pdf=PdfDocument.Open(file);
            if (pdf.NumberOfPages>1500) throw new InvalidDataException("PDF 超过 1500 页，请分章节导入。");
            bool legend=false;
            for(int n=1;n<=pdf.NumberOfPages;n++)
            {
                var page=pdf.GetPage(n);
                var headers=new List<UglyToad.PdfPig.Core.PdfRectangle>();
                if (legend)
                {
                    foreach(var p in page.Paths)
                    {
                        if(!p.IsFilled || p.FillColor==null)continue;
                        var box=p.GetBoundingRectangle();
                        if (!box.HasValue || box.Value.Width<page.Width*.4 || box.Value.Height<6 || box.Value.Height>40)continue;
                        var rgb=p.FillColor.ToRGBValues();
                        if (rgb.Item1>.25 && rgb.Item1<.66 && rgb.Item2>rgb.Item1+.03 && rgb.Item3>rgb.Item2+.03 && rgb.Item3-rgb.Item1<.24)
                            headers.Add(box.Value);
                        if(headers.Count>1000){headers.Clear();break;}
                    }
                }
                if(page.Letters.Count>100000)throw new InvalidDataException("PDF 单页文字过多，请改用 TXT 文件。");
                var letters=page.Letters.Where(l=>!string.IsNullOrWhiteSpace(l.Value)).OrderByDescending(l=>l.StartBaseLine.Y).ToArray();
                for(int i=0;i<letters.Length;)
                {
                    int start=i++;
                    double y=letters[start].StartBaseLine.Y;
                    double height=Math.Max(2,Math.Min(55,letters[start].PointSize));
                    while (i<letters.Length && y-letters[i].StartBaseLine.Y<=Math.Max(1.4,height*.33))i++;
                    var line=new StringBuilder();
                    Letter prev=null;
                    bool highlighted=false;
                    foreach(var l in letters.Skip(start).Take(i-start).OrderBy(c=>c.StartBaseLine.X))
                    {
                        double x=l.StartBaseLine.X;
                        if(prev==null)highlighted=headers.Any(h=>x>=h.Left-1 && x<h.Right && y>h.Bottom-1 && y<h.Top+1);
                        else
                        {
                            // Several PDF producers simulate bold with displaced glyphs.
                            if(prev.Value==l.Value && Math.Abs(x-prev.StartBaseLine.X)<=height*.12)continue;
                            double gap=x-prev.EndBaseLine.X;
                            if(gap>height*.18)line.Append(' ');
                        }
                        line.Append(l.Value);
                        prev=l;
                    }
                    if(highlighted)result.Append("【推荐】");
                    result.Append(line).Append('\n');
                    if(result.Length>GuideReader.MaxCharacters)throw GuideReader.TooLong();
                }
                result.Append('\n');
                // Plain guides need no colours. Use an optional hint only if
                // the guide itself explicitly identifies blue-grey as best.
                if(!legend && n<=8)
                {
                    string intro=result.ToString().Replace(" ","").Replace("\n","");
                    legend=Regex.IsMatch(intro,@"最佳路线.{0,75}(?:圈起来|标记为).{0,25}蓝灰色");
                }
            }
            return result.ToString();
        }
    }
}


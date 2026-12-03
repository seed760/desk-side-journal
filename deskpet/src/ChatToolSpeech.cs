using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private sealed class MisplacedToolMarkupException : IOException
        {
            internal MisplacedToolMarkupException() : base("模型把工具调用写进了回复正文。这次没有可显示的回复，请重试。") {}
        }

        private static readonly Regex DsmlTag=new Regex(@"<\s*/?\s*[|｜]+\s*DSML\s*[|｜]+\s*(?:function_calls|tool_calls|calls|invoke|parameter)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex MarkdownCode=new Regex(@"```[\s\S]*?```|`[^`\r\n]+`");

        internal static bool ContainsMisplacedToolMarkup(string content)
        {
            if (String.IsNullOrEmpty(content) || content.IndexOf("DSML",StringComparison.OrdinalIgnoreCase)<0) return false;
            // The mood envelope may escape markup in its speech or quote user-supplied markup as evidence.
            if (content.TrimStart().StartsWith("{",StringComparison.Ordinal)) {
                try {
                    var envelope=Serializer().DeserializeObject(content) as Dictionary<string,object>;
                    object reply;
                    if (envelope!=null && envelope.TryGetValue("reply",out reply) && reply is string) content=(string)reply;
                }
                catch (ArgumentException) {} catch (InvalidOperationException) {}
            }
            if (!DsmlTag.IsMatch(content)) return false;
            // An explanation may quote the wire syntax as code. A bare call is never an action or speech.
            string prose=MarkdownCode.Replace(content,"").Trim();
            return prose.Length==0 || DsmlTag.IsMatch(prose);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private sealed class ModelWindowExceededException : InvalidOperationException
        {
            internal ModelWindowExceededException() : base("模型接口报告这次请求超过上下文窗口，没能继续生成回复。请核对接口的窗口设置，或缩小本次查询范围。") {}
            internal static bool Matches(string body)
            {
                return !String.IsNullOrEmpty(body) && Regex.IsMatch(body,
                    @"context_length_exceeded|maximum context length|(?:exceeds?|exceeded|too (?:large|long) for) (?:the |this |model.s )?(?:context window|context length)|上下文(?:窗口|长度).{0,12}超(?:出|过|限)",
                    RegexOptions.IgnoreCase);
            }
        }

        private sealed partial class ChatToolConversation
        {
            // Called outside the transport fallback: an oversized observation is a send failure,
            // never a string to persist as the pet's reply. Keep reasoning and tool-call IDs intact.
            private void FitToolContinuation(StoredApi api,List<Dictionary<string,string>> context,Dictionary<string,object> payload)
            {
                int limit=ContextWindowBudget.InputLimit(api);
                object schemas;
                int schemaCost=payload.TryGetValue("tools",out schemas) ? ContextWindowBudget.Estimate(Serializer().Serialize(schemas)) : 0;
                long total=(long)ContextWindowBudget.MeasureMessages(context)+schemaCost;
                var costs=new Dictionary<object,int>();
                int latest=0;
                for (int i=0;i<transcript.Count;i++) {
                    object message=transcript[i];
                    var fields=message as Dictionary<string,object>;
                    if (fields!=null && Equals(fields["role"],"assistant")) latest=i;
                    // Pixels are separately accounted for by vision models. Never tokenize base64.
                    int cost=visualMessages.Contains(message) ? ContextWindowBudget.ImageAllowance+40 :
                        ContextWindowBudget.Estimate(Serializer().Serialize(message))+6;
                    costs[message]=cost;
                    total+=cost;
                }
                for (int i=0;i<latest && total>limit;i++) {
                    object message=transcript[i];
                    if (visualMessages.Remove(message)) {
                        transcript.RemoveAt(i--);
                        latest--;
                        total-=costs[message];
                        continue;
                    }
                    var fields=message as Dictionary<string,object>;
                    if (fields==null || !Equals(fields["role"],"tool")) continue;
                    string content=(string)fields["content"];
                    if (content.Length<=260) continue;
                    fields["content"]=Serializer().Serialize(new {earlier_observation_excerpt=Clip(content,160),
                        note="较早工具回执已缩短。请以仍可见的原文为据。"});
                    total+=ContextWindowBudget.Estimate(Serializer().Serialize(fields))+6-costs[message];
                }
                // If the latest actual results fit without another round of tools, ask only for speech.
                if (total>limit && payload.Remove("tools")) total-=schemaCost;
                service.RecordContextEstimate(owner.Id,api,(int)Math.Min(Int32.MaxValue,total));
                if (total>limit)
                    throw new InvalidOperationException("本轮工具结果和必要的调用记录超过当前模型窗口，没能继续生成回复。可以缩小查询范围，或选择窗口更大的模型。");
                payload["messages"]=context.Cast<object>().Concat(transcript).ToArray();
            }
        }
    }
}

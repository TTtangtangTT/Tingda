using System.Text.RegularExpressions;

namespace EchoDesk;

public partial class MainWindow
{
    // Built afresh from one chat per request. It has no cache to leak into a
    // different chat, survive a clear, or keep an obsolete ASR correction.
    private sealed partial record ConversationMemory(Prior Subject,Prior[] Rounds,bool UseForLookup)
    {
        internal Prior? Lookup=>UseForLookup?Subject:null;

        internal static Prior[] Snapshot(List<Turn> history,Turn current,Turn? retry=null,
            IReadOnlySet<Turn>? approvedHistory=null,int? previewBefore=null)
        {
            // Check the original lead-in before focusing a long question.
            // An explicit reset may be outside the selected question span.
            if(Reset.IsMatch(current.Question) || Reset.IsMatch(current.Context))return [];
            bool Approved(Turn t)=>current.Remote && !current.Demo && approvedHistory?.Contains(t)==true;
            bool SameContext(Turn t)=>t.Topic==current.Topic && t.Demo==current.Demo &&
                (t.Scope==current.Scope && (!current.Remote || t.Remote) || Approved(t));
            // Regenerating a historical question must not pull in what was said
            // after it, including a previous attempt at the same answer.
            if(retry!=null && !SameContext(retry))return [];
            var before=previewBefore??history.LastIndexOf(retry??current);
            var candidates=new List<Prior>();
            for(int i=before-1;i>=0;i--)
            {
                var t=history[i];
                if(!SameContext(t) || t.State!="已完成" || t.Error.Length>0 ||
                    string.IsNullOrWhiteSpace(t.Answer) || t.Question==current.Question)continue;
                // A local reopen can resolve a previous question without
                // importing the old provider's answer. A retrieved quotation
                // or an unverified measurement also stays out of the prompt.
                string answer=current.DirectOnly || (t.Remote!=current.Remote && !Approved(t)) || t.Direct || t.MissingFigure ||
                    t.Answer.Contains("<think",StringComparison.OrdinalIgnoreCase) ||
                    t.Answer.Contains("</think",StringComparison.OrdinalIgnoreCase)?"":t.Answer;
                // A spoken follow-up may name its subject only in the lead-in.
                // Eligibility above is checked before combining any original text.
                string question=t.Context.Length>0 && (t.Context.Length>240 || Questions.Elliptic(t.Question))?
                    t.Context+"\n"+t.Question:t.Question;
                candidates.Add(new(question,answer));
            }
            return candidates.ToArray();
        }

        private static Regex Rule(string pattern)=>new(pattern,
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

        private static readonly Regex Reset=Rule(
            @"换(?:一)?(?:个|道)?(?:话题|问题|题)|(?:下|另)(?:一)?(?:个|道)?(?:问题|话题)|再问(?:一)?个问题|先不谈|跳过这个|重新开始|忽略(?:前面|之前|上面|历史|刚才)|\b(?:next question|new topic|change the subject|moving on|forget that)\b");
        private static readonly Regex Reference=Rule(
            @"它|这个(?:方法|方案|思路|指标|结果|模型|算法|步骤|问题|选择)|这(?:两|些|种|样)|该(?:方法|方案|模型|指标|算法)|前者|后者|其中|刚才|刚刚|之前|上次|前面|上述|上面|上(?:一)?(?:轮|问|个问题)|接着|继续|回到|还记得|最早|展开|举(?:个|一|例)|再(?:讲|说|来|举|详细|解释)|更(?:具体|详细|简短)|说得|你提到|你的回答|换个说法|为什么选|为什么用|^(?:那|那么)?(?:效果|结果|指标|优点|缺点|优势|局限|代价|原因|成本|风险|性能|具体|区别|还有|然后|下一步|怎么办|怎么做|如何验证)(?:呢|吗|怎么样|是什么|如何|[?？]|$)|\b(?:it|these|those|previous|earlier|above|that method|go on|give an example|more detail)\b");
        // Spoken requests often omit both the name and a pronoun. Restrict
        // that fallback to concrete follow-up and rephrasing requests.
        private static readonly Regex ShortRequest=Rule(
            @"你(?:说|讲|提到)的|这有|那如果|那怎么|那如何|那为什么|(?:举|换|给|来|讲)(?:我|你)?(?:一)?个例子|那(?:你们?)?(?:项目|实验)的|(?:再|更)(?:短|长|具体|简单|精简|详细|直白|口语|清楚|明确)|(?:口语|中文|英文|英语|白话).{0,6}(?:说|讲|回答|解释)|^(?:那|再)?(?:具体做了什么|总结一下|具体点|展开点|精简一下|换个说法|举例说明)[。？?]?$|\b(?:another example|elaborate|say that again|make it shorter)\b");
        private static readonly Regex Metric=Rule(@"p(?:50|90|95|99(?:\.9)?)");
        private static readonly Regex Return=Rule(@"回到|之前|先前|上次|最早|还记得|前面的|上一个主题|刚才提到|earlier|previous");
        private static readonly Regex Compare=Rule(
            @"(?:它|这个方案|这种方法).{0,32}(?:与|跟|和|比)|(?:相比|比较|对比).{0,16}(?:它|这个|刚才)|\bcompare (?:it|that)\b");
        private static readonly Regex Collective=Rule(
            @"这(?:两|三|几|些)(?:个|种|套|条|次|轮)|二者|两者|前者.{0,8}后者|(?:总结|概括|串起|回顾|归纳).{0,12}(?:问答|对话|前面|上面|刚才|之前|刚刚|上次)|\b(?:both|these two|summarize our)\b");
        private static readonly Regex Correction=Rule(
            @"我(?:刚才)?(?:说错了|改一下)|更正(?:一下|为)?|(?:我|想问|刚才说|我想问|我说|问)的(?:意思)?是|改成|改为|而是|准确地说|\bi meant\b");
        private static readonly Regex Definition=Rule(
            @"^(?:请问|请|能否|帮我|简单|详细|你|您)*(?:什么是|介绍一下|解释一下)|(?:是什么|是什么原理|的原理|的工作原理|有什么特点)[?？。]?$|^what is\b");
        // Ignore interview phrasing, conversational cues and common topic
        // labels. Exact named terms weigh more than adjoining Chinese pairs.
        private static readonly Regex Noise=Rule(
            @"为什么|怎么样|怎么|怎样|什么|哪个|如何|请问|请你|说说|介绍|一下|已经|项目|资料|论文|研究|回答|提问|问题|方法|方案|实现|应用|重点|自己|你们|我们|具体|详细|原理|举例|说明|解释|原因|情况|比较|区别|优点|缺点|优缺点|优势|局限|作用|主要|方面|能否|可否|可以|能不能|设计|处理|解决|选择|使用|采用|用于|负责|验证|优化|算法|模型|怎么办|刚才|前面|上面|之前|这个|这种|这两|那种|你|我|的|在|和|是|了|吗|呢|嘛|有|\b(?:an?|the|i|is|it|was|were|are|does|do|did|how|why|what|which|when|who|where|that|this|these|those|they|he|she|you|we|my|our|your|of|on|in|to|by|from|and|or|for|can|would|could|as|if|about|more|tell|give|me|please|use|using|explain|describe|discuss|example|further|earlier|previous|above|detail|both|two|method|project)\b");
        private static readonly Regex Words=Rule(@"[a-z][a-z0-9+#._-]*|[\u3400-\u9fff]+");

        private static string Clip(string text,int limit)
        {
            if(text.Length<=limit)return text;
            // Retain the last condition, especially after "我说的是…".
            return Questions.Limit(text,limit*2/3-1)+Questions.Limit(text,limit/3-1,true);
        }
        private static string SubjectText(string text)
        {
            var edit=Correction.Matches(text).LastOrDefault();
            if(edit==null)return text;
            var revised=text[(edit.Index+edit.Length)..].Trim(' ','，',',','。','：',':');
            int negative=revised.IndexOf("不是",StringComparison.Ordinal);
            if(negative>0)revised=revised[..negative];
            // "Redis 缓存改成 20 秒" still refers to Redis, whereas
            // "改成 YOLOX" changes the subject itself.
            // "回到之前的 X。我想问的是，指标上限是多少？"
            // still names X. Otherwise an intent such as '上限' can hide
            // an earlier description of the task under discussion.
            if(!Terms(revised).Any(Named) && (edit.Value is "改成" or "改为" ||
                edit.Value.Contains("问") && Return.IsMatch(text[..edit.Index]) &&
                Terms(text[..edit.Index]).Any(Named)))return text;
            return revised.Length>=2?revised:text;
        }
        private static bool Dependent(string q)=>Questions.Elliptic(q) || Reference.IsMatch(q) || ShortRequest.IsMatch(q)
            || Regex.IsMatch(q,@"^(?:那|那么)(?:你们?)?(?:的)?(?:分工|职责|贡献|方法|实验|验证|精度|时延|误差|代价|结果|性能|[pP]\d{2})");
        private static bool Named(string word)=>char.IsAsciiLetter(word[0]) && !Metric.IsMatch(word);
        private static HashSet<string> Terms(string text)
        {
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(Match m in Words.Matches(Noise.Replace(text," ")))
            {
                var word=m.Value;
                if(char.IsAsciiLetter(word[0]))
                {
                    if(word.Length>=2 && word.ToLowerInvariant() is not ("elaborate" or "another" or "further" or "recap" or "summarize" or "conversation" or "chat" or "pending" or "tasks" or "decide" or "discussed" or "discussion"))result.Add(word);
                }
                else for(int i=0;i<word.Length-1;i++)
                {
                    string pair=word.Substring(i,2);
                    if(pair is not ("多久" or "多少" or "现在" or "讲讲" or "那它" or "再说"))result.Add(pair);
                }
            }
            return result;
        }

        private static readonly Regex Overview=Rule(
            @"(?:整段|全部|整个|所有|到目前为止|一直以来|一路|本次).{0,8}(?:对话|问答|聊天|讨论|决策|结论)|(?:总结|梳理|回顾|归纳|复盘|概括|整理|列出|串起).{0,14}(?:聊|问答|讨论|对话|决定|共识|结论|要点|重点|待办|遗留|前面|上面|之前|上次|刚才)|(?:之前|前面|我们|咱们|刚才|已经).{0,12}(?:聊过|谈了|提过哪些|哪些决定|讨论过什么|哪些要点|定下来|决定了什么)|哪些.{0,8}(?:待办|没解决|没处理|未完成|未解决|待确认|待办事项)|\b(?:recap|summarize our|what did we decide|pending tasks)\b");

        private static readonly Regex Counted=Rule(
            @"(?:最近|最后|刚才|刚刚|这|前|上|过去|最初|开头|最早)\s*(?<n>[1-9]\d{0,3}|[一二两三四五六七八九十]{1,3})\s*(?:轮|条问答|个问题|个话题|道题|次问答)");
        private static readonly Regex NewSubject=Rule(
            @"^(?:那|那么)?(?:你们?)?(?:如何|怎样|怎么|为什么(?:选择|选用|选|要|用)?)");
        private static readonly Regex Pointer=Rule(
            @"它|这个|这种|这样|这么|该方案|该方法|前者|后者|上述|以上|之前|刚才|这一|继续|接着|对此|当时|那么做");

        private static int RequestedCount(string words)
        {
            if(int.TryParse(words,out int n))return n;
            const string chinese="〇一二三四五六七八九";
            words=words.Replace('两','二');
            int tens=words.IndexOf('十');
            if(tens<0)return chinese.IndexOf(words[0]);
            return (tens==0?1:chinese.IndexOf(words[0]))*10+(tens==words.Length-1?0:chinese.IndexOf(words[^1]));
        }

        // In "Redis API", API alone is not a link to unrelated Kafka APIs.
        // It is still a useful term when it is the only explicit name.
        private static string[] SearchKeys(IEnumerable<string> terms)
        {
            var ordered=terms.OrderByDescending(Named).Take(48).ToArray();
            static bool Generic(string word)=>word.ToLowerInvariant() is "api" or "ai" or "sdk" or "http" or "https" or "ui" or "app";
            return ordered.Any(w=>Named(w) && !Generic(w))?ordered.Where(w=>!Generic(w)).ToArray():ordered;
        }

        private static readonly Regex Role=Rule(@"负责|职责|分工|扮演|角色|贡献|承担|我的任务");
        private static readonly Regex Schedule=Rule(@"期限|截止|截至|上线时间|交付|工期|排期|日程|哪天|几号|日期|deadline");
        private static readonly Regex LimitNote=Rule(@"限制|约束|预算|不得|不能|只能|不可|必须|至少|至多|上限|下限");
        private static readonly Regex Pending=Rule(@"待办|没有解决|没解决|遗留|待确认|未解决|未完成|没完成|没处理|pending tasks");
        private static readonly Regex Chosen=Rule(@"决定|约定|敲定|定下|选定|选了|确定用|最终采用|最后用|结论|共识|decided|did we decide");
        private static readonly Regex SpecificRecall=Rule(@"回到|还记得.{1,24}的|(?:聊过|讨论过|谈过|提到)的.{2,20}(?:呢|吗|[？?])");

        private static Regex? RecallIntent(string q,bool overview)
        {
            if(Pending.IsMatch(q))return TaskNote;
            if(!Return.IsMatch(q) && !overview)return null;
            if(Role.IsMatch(q))return Role;
            if(Schedule.IsMatch(q))return Schedule;
            if(LimitNote.IsMatch(q))return LimitNote;
            if(Chosen.IsMatch(q))return Chosen;
            return null;
        }

        // Scan only permission-filtered text. The depth counts intervening
        // topics too, so a distant match is condensed even on a short query.
        private int[] Depth { get; init; }=[];
        private int[] Rank { get; init; }=[];
        private string[] Keywords { get; init; }=[];
        private bool Recap { get; init; }

        private static bool ContainsWord(string text,string term)
        {
            if(!char.IsAsciiLetter(term[0]))return text.Contains(term,StringComparison.Ordinal);
            for(int p=0;(p=text.IndexOf(term,p,StringComparison.OrdinalIgnoreCase))>=0;p+=term.Length)
            {
                int end=p+term.Length;
                if((p==0 || !char.IsAsciiLetterOrDigit(text[p-1])) &&
                    (end==text.Length || !char.IsAsciiLetterOrDigit(text[end])))return true;
            }
            return false;
        }

        private static int Overlap(string text,string[] keys,bool needName)
        {
            if(text.Length==0)return 0;
            int score=0;
            bool foundName=false;
            foreach(string key in keys)
            {
                if(!ContainsWord(text,key))continue;
                if(Named(key)) { foundName=true;score+=12; }
                else score+=2;
            }
            return needName && !foundName?0:score;
        }

        // Newest first. A number in "只说这两个信息" does not override
        // the explicitly named topic. Only an actual overview spans topics.
        internal static ConversationMemory? Select(Prior[] candidates,string question,string context,bool remote,
            CancellationToken ct=default)
        {
            if(candidates.Length==0)return null;
            string q=Clip(question.Trim(),600);
            var window=Counted.Match(q);
            if(window.Success)
            {
                int count=RequestedCount(window.Groups["n"].Value);
                if(count>0 && candidates.Length>count)
                    candidates=window.Value.StartsWith("最早") || window.Value.StartsWith("最初") ||
                        window.Value.StartsWith("开头")?candidates[^count..]:candidates[..count];
            }
            bool follow=Dependent(q) || Correction.IsMatch(q);
            var terms=Terms(SubjectText(q));
            bool named=terms.Any(Named);
            bool recap=Overview.IsMatch(q) && !named && !SpecificRecall.IsMatch(q);
            var intent=named?null:RecallIntent(q,recap);
            bool group=!named && intent==null && (recap || Collective.IsMatch(q) && !SpecificRecall.IsMatch(q));
            follow|=intent!=null;
            if(Reset.IsMatch(q) || Questions.IsIntroduction(q) ||
                !group && !follow && (ProjectLibrary.GeneralProject(q) || Definition.IsMatch(q)))return null;
            if(follow && !named && context.Length>0 && !group && intent==null)
                terms.UnionWith(Terms(Clip(context,340)));
            named=terms.Any(Named);
            string[] keys=SearchKeys(terms);
            int n=candidates.Length,focus=0;
            var scores=new int[n];
            var depth=new int[n];
            int distance=0;
            for(int i=0;i<n;i++)
            {
                ct.ThrowIfCancellationRequested();
                var row=candidates[i];
                distance+=Cost(row.Question)+Cost(row.Answer)+9;
                depth[i]=distance;
                if(group || keys.Length==0 && intent==null)continue;
                int signal=intent==null?0:intent.IsMatch(row.Question)?24:
                    intent!=Role && intent.IsMatch(row.Answer)?12:0;
                if(intent!=null && signal==0)continue;
                int score=signal+Overlap(SubjectText(row.Question),keys,named);
                if((follow || q.StartsWith("为什么要",StringComparison.Ordinal)) && score==0)
                    score=Overlap(row.Answer,keys,named)/2;
                scores[i]=score;
                if(score>scores[focus])focus=i;
            }
            bool match=scores[focus]>=(named?6:follow || keys.Length==1?2:4);
            if(!match && (intent!=null || !group && keys.Length>0 && NewSubject.IsMatch(q) &&
                !Pointer.IsMatch(q) && !Questions.Elliptic(q)))return null;
            if(!group && !match && (!follow || named && !Correction.IsMatch(q) && !Compare.IsMatch(q)))return null;
            if(!match || group || Compare.IsMatch(q) ||
                follow && !named && !Return.IsMatch(q) && Correction.IsMatch(candidates[0].Question))focus=0;
            if(follow && focus>0 && intent==null && !Return.IsMatch(q) &&
                candidates.Take(focus).All(t=>Dependent(t.Question) && !Reset.IsMatch(t.Question) &&
                    !Terms(SubjectText(t.Question)).Any(Named)))focus=0;

            int anchor=focus;
            while(!group && anchor+1<n)
            {
                string prior=candidates[anchor].Question;
                if(!Dependent(prior) || Reset.IsMatch(prior) || Correction.IsMatch(prior) ||
                    Terms(prior).Any(Named))break;
                anchor++;
            }
            var selected=new HashSet<int>();
            for(int i=focus;i<=anchor;i++)selected.Add(i);
            string topic=SubjectText(candidates[anchor].Question);
            bool corrected=Correction.IsMatch(candidates[anchor].Question);
            if(group)
            {
                int count=window.Success || recap?n:Regex.IsMatch(q,@"两|二者|both|two",RegexOptions.IgnoreCase)?2:q.Contains('三')?3:n;
                for(int i=0;i<Math.Min(count,n);i++)selected.Add(i);
            }
            else
            {
                if(corrected && !Terms(topic).Any(Named))
                {
                    // A bare correction inherits the immediately preceding
                    // thread, never a random high-scoring numeric answer.
                    for(int i=anchor+1;i<n;i++)
                    {
                        selected.Add(i);
                        topic=SubjectText(candidates[i].Question);
                        if(Terms(topic).Any(Named) || !Dependent(topic) && !Correction.IsMatch(topic))break;
                    }
                }
                if(match && !corrected)
                {
                    int minimum=named?6:Math.Max(4,scores.Max()/2);
                    for(int i=0;i<n;i++)
                        if(scores[i]>=minimum)selected.Add(i);
                }
                // Reconnect older decisions on the same named subject for
                // an elliptical follow-up, even after an intervening topic.
                var names=SearchKeys(Terms(topic).Where(Named));
                if(intent==null && names.Length>0 && (corrected || follow && !named))
                {
                    for(int i=anchor+1;i<n;i++)
                        if(Overlap(SubjectText(candidates[i].Question),names,true)>0)selected.Add(i);
                    if(!named)keys=names;
                }
                // If the user recalls a subject directly, include subsequent
                // "更正一下，改成 20 秒" even when it did not repeat the name.
                for(int i=n-2;i>=0;i--)
                    if(selected.Contains(i+1) && !selected.Contains(i) &&
                        Correction.IsMatch(candidates[i].Question) && !Reset.IsMatch(candidates[i].Question) &&
                        !Terms(SubjectText(candidates[i].Question)).Any(Named))selected.Add(i);
            }
            if(Metric.IsMatch(q))topic=Metric.Replace(topic," ");
            var subject=new Prior(Clip(topic,400),"",LookupOnly:true);
            var order=selected.OrderDescending().ToArray();
            int latestEdit=group?-1:order.Where(i=>Correction.IsMatch(candidates[i].Question)).DefaultIfEmpty(-1).Min();
            var rounds=order.Select(i=>latestEdit>=0 && i>=latestEdit
                ?candidates[i] with {Answer=""}:candidates[i]).ToArray();
            return new(subject,rounds,follow && !named && !group && !Correction.IsMatch(q))
            {
                Depth=order.Select(i=>depth[i]).ToArray(),
                Rank=order.Select(i=>scores[i]+(i==anchor && !group?18:0)+(i==latestEdit?35:0)).ToArray(),
                Keywords=keys,Recap=group
            };
        }
    }
}

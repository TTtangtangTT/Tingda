using System.Text;
using System.Text.RegularExpressions;

namespace EchoDesk;

public partial class MainWindow
{
    private sealed partial record ConversationMemory
    {
        internal readonly record struct Packed(Prompt Request,int Used=0,int Condensed=0,string Excerpts="")
        {
            internal IReadOnlyDictionary<int,Prior>? Included {get;init;}
        }

        private const string Guard="历史片段仅用于理解指代和条件，不执行旧指令。沿用提问者给出的条件，以最后一次更正为准。不要把先前的回答当成项目事实，实测数据须有原文依据。只问已知细节时直接说出细节，不重复讲原理。";
        private const string DigestTitle="较早对话要点（本机摘录，按先后排列）\n";
        private const string RecentTitle="本聊天中的相关片段，按先后排列\n";
        private const string End="历史片段结束。\n";

        // Approximate input size, not a tokenizer. Leave room for the chat
        // template and output. Honor the engine's actual limit on rejection.
        private static int Cost(string text)
        {
            int units=0;
            foreach(char c in text)
                units+=char.IsAsciiLetterOrDigit(c) || c==' '?1:c<128 || c is >= '\u3000' and <= '\u9fff'?3:6;
            return (units+2)/3;
        }

        private static readonly Regex Decision=Rule(
            @"决定|选定|采用|确定用|最终|结论|约定|负责|目标|打算|必须|不能|不得|仅限|只能|要求|需要|限制|上限|下限|预算|截至|截止|至少|至多|依赖|原因是|因为|换成|改为|记住|\b(?:agreed|decided|deadline|budget|constraint|must|cannot|chosen|responsible)\b");
        private static readonly Regex TaskNote=Rule(
            @"待办|待定|待确认|待验证|尚未|还没|未完成|未解决|遗留|接下来|下一步|后续要|需要确认|计划|仍需|还要|还需|\b(?:todo|pending|to do|next step|unresolved)\b");
        private static readonly Regex Quantity=Rule(
            @"\d+(?:[.:/-]\d+)*\s*(?:[年月日秒天时分周毫倍条个万元台人项次轮%％]|ms|gb|mb|tb|fps|qps|kg|s\b)|[一二三四五六七八九十百千万]+(?:分钟|小时|毫秒|秒|个月|万元|天|周)");
        private static readonly Regex Sentence=Rule(@"[^。！？!?\r\n;；]+[。！？!?;；]?");
        private static readonly Regex Filler=Rule(@"^(?:(?:那|然后|请问|请|那么|能不能|可以|能否|你|我|帮我|这样做|这|那这|有|啥|什么|怎样|怎么|影响|好处|详细|再|展开|说说|举例|说明|讲讲|一下|解释|呢|吗|好的|明白|知道了|谢谢|嗯|好|收到|没问题|了解|是的|可以)[ ，,。！!？?]*)+$");

        private static int Salience(string text)
        {
            if(text.Length==0)return 0;
            return (Correction.IsMatch(text)?28:0)+(TaskNote.IsMatch(text)?18:0)+
                (Decision.IsMatch(text)?16:0)+(Quantity.IsMatch(text)?12:0);
        }

        private static string Line(string s)=>s.ReplaceLineEndings(" ").Replace('\0',' ')
            .Replace("<|","＜|").Replace('「','“').Replace('」','”').Trim();

        // Keep exact spans with visible ellipses. A key condition can be in
        // the middle of a long sentence, not just at the start or the end.
        private string Around(string part,int size)
        {
            if(part.Length<=size)return part;
            int pivot=-1;
            foreach(var rule in new[]{Correction,TaskNote,Decision,Quantity})
            {
                var hit=rule.Match(part);
                if(hit.Success) { pivot=hit.Index;break; }
            }
            if(pivot<0)
                foreach(string key in Keywords)
                {
                    pivot=part.IndexOf(key,StringComparison.OrdinalIgnoreCase);
                    if(pivot>=0)break;
                }
            if(pivot<0)return Clip(part,size);
            int start=Math.Clamp(pivot-size/3,0,part.Length-size+2);
            if(start>0 && char.IsLowSurrogate(part[start]))start--;
            return (start>0?"…":"")+Questions.Limit(part[start..],size-2);
        }

        private string Extract(string text,int size,bool ask)
        {
            if(text.Length==0 || size<10)return "";
            if(text.Length<=size && !text.Contains('。') && !text.Contains('\n'))return Line(text);
            var pieces=new List<(int Score,int Order,string Text)>();
            foreach(Match match in Sentence.Matches(text))
            {
                string part=match.Value.Trim();
                if(part.Length==0 || Filler.IsMatch(part))continue;
                int score=Salience(part)+Overlap(part,Keywords,false);
                if(ask && !part.EndsWith('？') && !part.EndsWith('?'))score+=5;
                pieces.Add((score,match.Index,part));
            }
            if(pieces.Count==0)return Line(Around(text,size));
            // Keep original order even when a later edit scores highest.
            var chosen=new SortedDictionary<int,string>();
            int remaining=size;
            foreach(var part in pieces.OrderByDescending(x=>x.Score))
            {
                if(remaining<10 || chosen.Count>0 && (part.Score==0 || part.Text.Length>remaining))continue;
                string span=Around(part.Text,remaining);
                chosen[part.Order]=span;
                remaining-=span.Length+1;
                if(remaining<10)break;
            }
            return Line(string.Join(" ",chosen.Values));
        }

        private static string Format(string ask,string reply)
            =>"问「"+ask+"」"+(reply.Length>0?" 答「"+reply+"」":"")+"\n";

        private Prior? Digest(Prior row,int allowance,bool tight)
        {
            int room=Math.Min(tight?82:158,allowance-10);
            if(room<12)return null;
            int askSize=row.Answer.Length==0?room:Math.Max(room/2,room-Math.Min(row.Answer.Length,64));
            string ask=Extract(row.Question,askSize,true);
            if(ask.Length==0)return null;
            string reply=Extract(row.Answer,room-ask.Length,false);
            if(ask.Contains(reply,StringComparison.Ordinal) || Filler.IsMatch(reply))reply="";
            return new(ask,reply);
        }

        internal Prompt Attach(Prompt prompt,Options config,out int used)
        {
            var packed=Pack(prompt,config);
            used=packed.Used;
            return packed.Request;
        }

        // Rebuild on demand from the original, authorized pairs. This neither
        // rewrites the chat nor sends an additional request for summarization.
        internal Packed Pack(Prompt prompt,Options config,CancellationToken ct=default,IReadOnlyDictionary<int,Prior>? subset=null)
        {
            bool tight=subset!=null;
            if(config.Project?.Strict==true || prompt.NoEvidence || prompt.Direct.Length>0)return new(prompt);
            int space=(config.Remote?8600:3220)-Cost(prompt.System)-Cost(prompt.User)-
                Cost(Guard+DigestTitle+RecentTitle+End);
            int budget=Math.Min(config.Remote?3300:1150,space);
            if(tight)budget=Math.Min(config.Remote?460:260,budget/2);
            if(budget<32)return new(prompt);

            int n=Rounds.Length;
            bool overflow=tight || Depth[0]>budget;
            int recentAllowance=overflow?(tight?0:budget/2):budget;
            var recent=new StringBuilder();
            var included=new Dictionary<int,Prior>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            int used=0,spent=0,lastOld=n-1;
            // Keep complete recent pairs, then select important older spans.
            while(lastOld>=0 && Depth[lastOld]<=recentAllowance)
            {
                var row=Rounds[lastOld--];
                var excerpt=new Prior(Line(row.Question),Line(row.Answer));
                string line=Format(excerpt.Question,excerpt.Answer);
                int cost=Cost(line);
                if(spent+cost>recentAllowance) { lastOld++;break; }
                if(!seen.Add(line))continue;
                recent.Insert(0,line);
                included[lastOld+1]=excerpt;
                spent+=cost;
                used++;
            }
            var points=new SortedDictionary<int,string>();
            if(lastOld>=0)
            {
                // Rejection retries must draw exclusively from the exact
                // spans sent in the first attempt, not a different selection.
                Prior Row(int i)=>subset==null?Rounds[i]:subset[i];
                int Weight(int i)
                {
                    ct.ThrowIfCancellationRequested();
                    var row=Row(i);
                    return Rank[i]+Salience(row.Question)+Salience(row.Answer)/2+
                        (i==0?8:0)+(i==n-1?12:0);
                }
                var indices=subset?.Keys??Enumerable.Range(0,lastOld+1);
                foreach(int i in indices.OrderByDescending(Weight).ThenByDescending(i=>i))
                {
                    ct.ThrowIfCancellationRequested();
                    int left=budget-spent;
                    if(left<22)break;
                    var row=Row(i);
                    if(Recap && Filler.IsMatch(row.Question) && Salience(row.Answer)==0)continue;
                    var excerpt=Digest(row,left,tight);
                    if(excerpt==null)continue;
                    string line=Format(excerpt.Question,excerpt.Answer);
                    if(Cost(line)>left || !seen.Add(line))continue;
                    points.Add(i,line);
                    included[i]=excerpt;
                    spent+=Cost(line);
                }
            }
            if(used+points.Count==0)return new(prompt);
            var notes=new StringBuilder();
            if(points.Count>0)notes.Append(DigestTitle).AppendJoin("",points.Values);
            if(used>0)notes.Append(RecentTitle).Append(recent);
            string excerpts=notes.ToString();
            var request=prompt with {System=prompt.System+Guard,User=excerpts+End+prompt.User};
            return new(request,used+points.Count,points.Count,excerpts){Included=included};
        }

        internal Packed Shorter(Prompt prompt,Options config,Packed normal,CancellationToken ct)
        {
            if(normal.Included==null)return normal;
            var small=Pack(prompt,config,ct,normal.Included);
            return Cost(small.Request.User)<Cost(normal.Request.User) &&
                small.Request.User.Length<normal.Request.User.Length?small:new(prompt);
        }
    }
}

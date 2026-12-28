namespace EchoDesk;

// Only the approved topic is a cache key. No grant survives an archive restore.
internal sealed class QuestionWebCache
{
    private sealed record Entry(WebPage? Page,long Until);
    private readonly Dictionary<string,Entry> entries=new(StringComparer.Ordinal);
    private const int Limit=24;
    internal void Clear()=>entries.Clear();

    // A known short explanation is already on disk. Pre-read it with the
    // question, keeping the original system prefix and decoder draft intact.
    // It is labelled separately from pages that have actually been fetched.
    internal static Prompt WithPrimer(Prompt prompt,string question)
    {
        if(prompt.Facts.Length>0 || prompt.NoEvidence || prompt.Direct.Length>0 ||
            question.Length>320 || !QuestionSearchTerms.HasTechnicalIntent(question))return prompt;
        var hints=QuestionSearchTerms.Select(question)
            .Select(t=>ConceptSource.For(t)?.Finish(t,null,""))
            .Where(p=>p is {Related:false,Local:true}).OfType<WebPage>().ToArray();
        if(hints.Length==0)return prompt;
        return prompt with
        {
            User="原理参考（非个人经历）："+string.Join("\n",hints.Select(p=>p.Term+" "+p.Primer))+"\n"+prompt.User,
            Reference=string.Join("\n\n",hints.Select(p=>ChatResearch.Citation(p)))
        };
    }

    internal bool TryGet(string term,out WebPage? page)
    {
        page=null;
        if(!entries.TryGetValue(term,out var hit))return false;
        if(hit.Until<=Environment.TickCount64){entries.Remove(term);return false;}
        page=hit.Page;
        return true;
    }

    internal void Put(string term,WebPage? page,SmartTermPlan? grant=null)
    {
        if((!QuestionSearchTerms.IsAllowed(term) && grant?.Allows(term)!=true) ||
            page!=null && !Usable(page,term))return;
        if(entries.Count>=Limit && !entries.ContainsKey(term))
            entries.Remove(entries.MinBy(x=>x.Value.Until).Key);
        // A temporary failure must neither cause a request storm nor mask a
        // connection that recovers a little later.
        long ttl=page is {Local:false}?30*60_000:30_000;
        entries[term]=new(page,Environment.TickCount64+ttl);
    }

    internal static bool Usable(WebPage page,string term)=>
        page.Term==term && page.Excerpt.Trim().Length>0 && page.Excerpt.Length<=4096 &&
        page.Title.Length<=512 && page.Url.Length<=2048 &&
        Uri.TryCreate(page.Url,UriKind.Absolute,out var uri) && uri.Scheme==Uri.UriSchemeHttps &&
        uri.UserInfo.Length==0 && uri.IsDefaultPort;

    // This synchronous read never starts a request. A pronoun can reuse a
    // previously confirmed topic but cannot send any historical words online.
    internal string[] NewMatches(string q)
    {
        if(entries.Count==0 || !QuestionSearchTerms.Eligible(q) || q.Length>1800)return [];
        string focus=QuestionSearchTerms.Focus(q,default);
        return entries.Keys.ToArray().Where(t=>!QuestionSearchTerms.IsAllowed(t) &&
            SmartTermPlan.Mentions(focus,t) && TryGet(t,out _)).Take(2).ToArray();
    }

    internal WebPage[] ForQuestion(string q,Prior? prior,Prompt prompt,bool smart=false)
    {
        if(entries.Count==0 || prompt.NoEvidence || prompt.Direct.Length!=0 ||
            ChatResearch.Personal(q) || q.Length>1800)return [];
        string[] Match(string text)
        {
            var known=QuestionSearchTerms.Select(text);
            if(!smart)return known;
            var added=NewMatches(text);
            return added.Length==0?known:known.Take(1).Concat(added).Take(2).ToArray();
        }
        var terms=Match(q);
        if(terms.Length==0 && prior!=null && prior.Question.Length<=1800 &&
            (Questions.Elliptic(q) || q.StartsWith("它") || q.StartsWith("那它") ||
             q.StartsWith("这种方法") || q.StartsWith("这个算法")))
            terms=Match(prior.Question);
        var pages=new List<WebPage>(2);
        foreach(string term in terms)
            if(TryGet(term,out var page) && page!=null)pages.Add(page);
        return pages.ToArray();
    }

    // Mentioning a tool is not an explanation of how it works. Only skip the
    // automatic lookup if the same term actually has explanatory evidence.
    internal static bool Explained(string term,string facts)
    {
        if(facts.Length==0)return false;
        foreach(var line in facts.Split(['\n','。','；','！','？'],StringSplitOptions.RemoveEmptyEntries))
        {
            if(line.Length<16 || !PublicTerms.Matches(term,line))continue;
            if(line.Contains("原理是") || line.Contains("指的是") || line.Contains("机制是") ||
                line.Contains("核心是") || line.Contains("工作方式") ||
                line.Contains("通过") && (line.Contains("实现") || line.Contains("从而") || line.Contains("减少")))
                return true;
        }
        return false;
    }
}

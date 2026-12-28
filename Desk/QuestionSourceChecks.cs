#if VERIFICATION
namespace EchoDesk;

internal static class QuestionSourceChecks
{
    internal static void Run(Action<string> say)
    {
        int checks=0;
        void Check(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException("Question source: "+reason);
            checks++;
        }
        foreach(var (term,spoken,host,idea) in new[]
        {
            ("数据库索引","database index","www.postgresql.org","写入"),
            ("MVCC","多版本并发控制","www.postgresql.org","快照"),
            ("B+树","B+ tree","opendsa-server.cs.vt.edu","叶节点"),
            ("联合索引","复合索引","www.postgresql.org","最左"),
            ("Redis","redis","redis.io","内存"),
            ("MySQL","mysql","dev.mysql.com","关系型"),
            ("检索增强生成","RAG","arxiv.org","检索"),
            ("自注意力机制","self-attention","arxiv.org","同一"),
            ("多头注意力","multi-head attention","arxiv.org","并行")
        })
        {
            var source=ConceptSource.For(term);
            Check(source!=null && ConceptSource.For(spoken)==source,"fixed alias "+term);
            var offline=source!.Finish(spoken,null,"检索超时");
            Check(offline is {Local:true,Related:false,Site:"内置参考",Detail:"检索超时"} &&
                offline.Topic==term && offline.Term==spoken && offline.Excerpt.Contains(idea) &&
                new Uri(offline.Url) is {Scheme:"https",Query:""} url && url.Host==host,"offline origin "+term);
            var hit=new WebPage(term,"公开站点",term,"https://example.invalid/entry","本次实际获取的摘录");
            var found=source.Finish(term,hit,"");
            Check(!found.Local && !found.Related && found.Site==hit.Site && found.Url==hit.Url &&
                found.Excerpt==hit.Excerpt && found.Primer==offline.Excerpt,"separate excerpt and primer "+term);
        }
        Check(ConceptSource.For("RAG")!.Paper=="2005.11401","original RAG paper");
        Check(ConceptSource.For("multi-version concurrency control")?.Topic=="MVCC","spoken hyphenated alias");
        foreach(string word in new[]{"RAGFlow","RedisX","客户数据库索引","B树","多维索引","团队 MVCC","RAG/internal"})
            Check(ConceptSource.For(word)==null,"do not silently remove modifiers "+word);
        say($"PASS {checks} question source checks: precise aliases, local labels, online citations and namesakes");
    }
}
#endif

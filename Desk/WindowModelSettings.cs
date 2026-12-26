using System.IO;

namespace EchoDesk;

public partial class MainWindow
{
    // One reusable connection per account. Loading it never selects a provider,
    // sends a request, or restores a grant to use a particular document.
    private AnswerService? answerService,storedService;
    private AnswerServiceStore? serviceStore;
    private AnswerServiceStore ServiceStore=>serviceStore??=new AnswerServiceStore(
        Path.GetDirectoryName(AppearanceData.FilePath) is {Length:>0} root?root:
            throw new InvalidDataException("无法取得本地用户目录。"));

    private void LoadAnswerService()
    {
        try { answerService=storedService=ServiceStore.Load(); }
        catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            answerService=storedService=null;
            Notify("未能读取这台电脑上的 API 配置，原文件已保留。当前仍使用本机回答。");
        }
    }
    private Preferences ModelSettings(bool preferApi)
    {
        var activeService=ActiveAnswerService;
        return new Preferences(options,activeService,preferApi,
            activeService==null?null:storedService==activeService,currentChat.Reading.Enabled);
    }
    private void RememberConfiguredService(Preferences dialog)
    {
        if(dialog.EditedService is not {} service)return;
        answerService=service;
        try
        {
            if(dialog.Remember)
            {
                ServiceStore.Save(service);
                storedService=service;
            }
            else if(storedService!=null)
            {
                ServiceStore.Delete();
                storedService=null;
            }
        }
        catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Notify(dialog.Remember?"本次可用，但未能保存新的 API 配置。请检查本机目录权限。":
                "未能清除已保存的 API，原配置仍留在本机。请在「模型设置」中重试删除。");
        }
    }

    private void ForgetAnswerService()
    {
        static Options WithoutService(Options cfg)=>cfg with {
            Remote=false,Key="",Endpoint="",Model="",AllowProjectApi=false,Scope=cfg.Scope+1
        };
        answerService=null;
        foreach(var chat in chats)
            if(chat.Settings.Remote || chat.Settings.Key.Length>0)chat.Settings=WithoutService(chat.Settings);
        if(options.Remote || options.Key.Length>0)
        {
            ApplySettings(WithoutService(options),skipAuto:true);
            RememberCurrent();
        }
        UpdateOptions();
        try
        {
            ServiceStore.Delete();
            storedService=null;
            Notify("已删除 API 配置。原有资料、概览和问答均已保留。");
        }
        catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Notify("已停止使用 API，但未能删除磁盘上的配置。请检查目录权限后重试。");
        }
    }
}

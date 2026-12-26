from pathlib import Path
import sys
from reportlab.pdfgen.canvas import Canvas
from reportlab.lib.pagesizes import A4
from reportlab.lib.colors import HexColor
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from pypdf import PdfReader

out = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent / '听答快速上手.pdf'
pdfmetrics.registerFont(TTFont("cn", r"C:\Windows\Fonts\msyh.ttc",subfontIndex=0))
pdfmetrics.registerFont(TTFont("bd", r"C:\Windows\Fonts\msyhbd.ttc",subfontIndex=0))
w, h = A4
p = Canvas(str(out),pagesize=A4)
p.setTitle("听答 · 面试与答辩助手快速上手")
p.setAuthor("听答")
dark="#16253E"
ink="#223554"
gray="#536683"
light="#DDE6F5"
teal="#2259CB"
def rect(x,top,width,height,fill,r=0):
    p.setFillColor(HexColor(fill))
    p.roundRect(x,h-top-height,width,height,r,stroke=0,fill=1)
def label(x,y,value,size=10.5,font="cn",color=ink,right=False):
    p.setFillColor(HexColor(color))
    p.setFont(font,size)
    length=pdfmetrics.stringWidth(value,font,size)
    if (not right and x+length>w-33) or (right and x-length<34):
        raise ValueError((x+length, value))
    (p.drawRightString if right else p.drawString)(x,h-y,value)
def rule(y,x=40,length=w-80):
    p.setStrokeColor(HexColor(light))
    p.setLineWidth(.65)
    p.line(x,h-y,x+length,h-y)
def section(pos,n,title):
    rect(40,pos-15,22,22,teal,7)
    label(47,pos+0.3,n,11,"bd","#FFFFFF")
    label(73,pos+1,title,14.4,"bd",dark)
def row(y,tag,desc,sub=None):
    label(73,y,tag,10.8,"bd",dark)
    label(150,y,desc)
    if sub: label(150,y+17,sub,10.2,"cn",gray)
def key(x,y,k,desc):
    rect(x,y-14,66,20,"#EBF3FF",4)
    label(x+33-pdfmetrics.stringWidth(k,'bd',9.5)/2,y,k,9.5,"bd",teal)
    label(x+77,y,desc,10.5)
def header(subtitle, name):
    rect(0,0,w,6,"#3388FF")
    p.drawImage(str(Path(__file__).parent/'logo.png'),38,h-76,46,46,mask="auto")
    label(94,61,'听答',23,'bd',dark)
    label(161,60.5,subtitle,14,'cn',gray)
    label(w-40,59,name,10.5,'bd',teal,True)
def eye(x,top):
    # Match the main window's capture-privacy control at normal size.
    p.saveState()
    p.translate(x,h-top)
    p.scale(.84,-.84)
    p.setStrokeColor(HexColor(teal))
    p.setLineWidth(1.65)
    p.setLineJoin(1)
    path=p.beginPath()
    path.moveTo(1.15,10)
    path.curveTo(2.85,6.35,6.15,3.9,10,3.9)
    path.curveTo(13.85,3.9,17.15,6.35,18.85,10)
    path.curveTo(17.15,13.65,13.85,16.1,10,16.1)
    path.curveTo(6.15,16.1,2.85,13.65,1.15,10)
    path.close()
    p.drawPath(path)
    p.circle(10,10,2.7)
    p.restoreState()
def end(page):
    label(40,804,"仅限非商业使用    ·    点左上角「听答」查看许可    ·    yiyeservice@163.com",9.3,"cn",gray)
    label(w-40,804,"听答  1.3.0       "+str(page)+" / 2",9.4,"bd",teal,True)
    p.showPage()
header('面试与答辩助手','快速上手')
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"打开「听答 1.3.exe」，先看「回答建议」旁的模型菜单",13,"bd",teal)
label(55,140,"如显示「获取模型」，可下载回答模型（约 2.50 GB）或选取已有文件。仅转写无需下载。",10.2)
section(191,'1','会前准备')
row(219,'试听','选求职面试或论文答辩，点「试用内置音频」。模型菜单里可查看本地模型信息。')
row(247,'添加资料','点「新聊天」，拖入文件或在「背景资料」中粘贴文字，再点「应用资料」。','输入「我在项目中负责什么？」按 Enter 发送，点「核对资料」检查原文。')
row(291,'选择来源','在 Windows 11 上，听答会优先匹配腾讯会议等正在播放声音的应用。','「指定应用」把同一应用合并成一行。可搜索名称或展开「更多应用」。')
rule(329)
section(358,'2','收听与回答')
row(387,'开始收听','先取得参与者同意，确认活动规则允许，再核对来源并点「开始收听」。','默认识别提问，也可选「逐句回答」或「仅转写」。漏掉问题时，点击转写即可提问。')
row(431,'自动续接','停顿后，听答会根据前后措辞，判断 30 秒内的发言是否在补充上一问。','补充内容会合并重答，新回答出现前仍显示原答。新问题在「历史问题」中单列。')
row(475,'保存聊天','结束时点「停止收听」。临时聊天在退出时清除，需要保留时点「保存聊天」。','按 Ctrl + S 加密保存资料、草稿、转写和问答。修改后再按一次。点「聊天」管理记录。')
rule(510)
section(540,'3','隐身模式')
eye(139,527)
label(w-40,541,"窗口右上角的眼睛图标    Ctrl+Shift+H",9.7,"cn",gray,True)
row(568,"开启","点眼睛图标切换到置顶小窗。收听需手动开始，请先在会议软件中核对共享预览。","Windows 10 2004 起可请求排除主窗口。共享方式不同，仍可能看到窗口或黑块。")
row(611,"关闭","先停止屏幕共享，再点带斜线的眼睛，恢复原窗口大小和置顶状态。","若保护失效，听答会遮住问答并停止收听。重试成功后，需重新开始收听。")
key(73,660,"Ctrl + R","开始或停止收听")
key(326,660,"Ctrl + 滚轮","调整回答字号")
rect(40,683,w-80,96,"#F3F7FD",10)
label(55,704,"没有转写时，先看音量条",12,"bd",dark)
label(55,724,"若没有声音，请检查来源。使用「播放设备」时，请选择会议软件所用的扬声器或耳机。",10)
label(55,742,"指定应用也会收听其子进程。选浏览器可能收到其他标签页的声音，选播放设备则会收到其他应用的声音。",9.9)
label(55,760,"语音在本机转写，不打开麦克风，不保存录音。快捷键只在听答窗口内生效。",9.9)
end(1)
header("项目资料、模型与联网检索","进阶设置")
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"只想查原文时，在「背景资料」勾选「仅依据资料回答」",13,"bd",teal)
label(55,140,"听答会在本机摘取原文，不调用回答模型，也不联网检索。找不到依据时会提示。",10.2)
section(187,"1","一个项目用一个聊天")
row(214,"批量导入","Ctrl + N 新建聊天，Ctrl + B 打开背景资料。可批量导入文件或直接拖入。","支持 PDF、DOCX、PPTX、XLSX、CSV、TXT、Markdown 和常见源码。")
row(255,"导入进度","在底部看进度或点「停止处理」。扫描件需先识别文字。点关键词可查原文。","每份最多 50 MB、80 万字，合计最多 200 份、500 万字。可另存项目为 .tingda。")
row(296,"项目概览","点「整理概览」时，模型只读选出的重点段落。提问时，听答还会回查原文。","点「用 API 整理」需单独确认，才会发送重点段落。换模型可沿用已有概览。")
rule(328)
section(352,"2","在本地模型和 API 之间切换")
row(379,"接入 API","在「模型设置」选「API 模型」，填 Chat Completions 地址、模型 ID 和密钥。","地址可用 /v1 结尾。本机接口可不填密钥。「测试连接」只发固定测试语。")
row(420,"保存配置","勾选「在这台电脑上记住 API」，用当前 Windows 账户加密保存配置。","包括地址、模型、密钥和流式设置。取消勾选并应用后仅本次有效，旧配置会移除。")
row(461,"切换与删除","重启后默认用本机。在「回答建议」旁的下拉菜单选「本地模型」或「API 模型」。","切换会停止当前回答。点「模型设置」里的「删除配置」，所有聊天都会停用 API。")
row(502,"资料权限","向 API 发送资料需在当前聊天另行授权。授权后，自动整理概览会发送重点段落。","服务商可收到提问、相关转写、上轮问答、原文或网页摘录，可能收费或留存文字。")
rule(534)
section(558,"3","联网检索")
label(w-40,559,"默认关闭    ·    仅当前聊天",9.7,"cn",gray,True)
row(585,"提前查询","点右上角「联网检索」，核对术语后开启。听答会提前查询资料中的公开技术词。","可以手动补充术语，输入的词会原样查询。请勿填写姓名、项目代号或密钥。")
row(626,"查询范围","可另勾选「也查询提问中出现的新技术词」，按内置词表匹配，不发整句问题。","自动检索不上传文件。站点可见术语或对应页面及 IP 地址，可能推知项目方向。")
row(667,"查看出处","回答时会选用相关网页片段。点「核对资料」查看原文和网页出处。","关闭检索或退出听答会清除网页缓存。已保存的问答仍保留引用片段。")
rect(40,700,w-80,78,"#F3F7FD",10)
label(55,721,"阅读与外观",12,"bd",dark)
label(55,742,"在「外观」中预览浅色、深色或跟随系统，选择主题色、字体、行距、加粗和 14–34 号回答文字。",9.9)
label(55,761,"窗口透明度可调至 0%–65%。在普通模式按 Ctrl + 0 恢复不透明，按 Ctrl + M 切换精简窗口。",9.9)
end(2)
p.save()
doc=PdfReader(out)
assert len(doc.pages)==2
txt="\n".join(page.extract_text() for page in doc.pages)
assert all(word in txt for word in [
    "听答 1.3.exe","1.3.0","新聊天","隐身模式","眼睛图标","Ctrl+Shift+H","保存聊天","腾讯会议",
    "停止收听","论文答辩","本地模型信息","指定应用","仅转写","音量条","仅依据资料","模型设置",
    "在这台电脑上记住 API","删除配置","用 API 整理","整理概览","联网检索","网页出处","IP 地址",
    "批量导入","透明度","核对资料","导入进度","仅限非商业使用","yiyeservice@163.com","获取模型"
])
print(out, len(txt))

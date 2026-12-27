from pathlib import Path
import sys
from reportlab.pdfgen.canvas import Canvas
from reportlab.lib.pagesizes import A4
from reportlab.lib.colors import HexColor
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from pypdf import PdfReader

base = Path(__file__).resolve().parent
out = Path(sys.argv[1]) if len(sys.argv) > 1 else base / '听答快速上手.pdf'
logo = base / 'logo.png'
if not logo.is_file():
    logo = base.parent / 'logo.png'
pdfmetrics.registerFont(TTFont("cn", r"C:\Windows\Fonts\msyh.ttc",subfontIndex=0))
pdfmetrics.registerFont(TTFont("bd", r"C:\Windows\Fonts\msyhbd.ttc",subfontIndex=0))
w, h = A4
p = Canvas(str(out),pagesize=A4)
p.setTitle("听答 1.5.0 · 面试与答辩助手快速上手")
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
    p.drawImage(str(logo),38,h-76,46,46,mask="auto")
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
    label(w-40,804,"听答  1.5.0       "+str(page)+" / 2",9.4,"bd",teal,True)
    p.showPage()
header('面试与答辩助手','快速上手')
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"打开「听答 1.5.exe」，先看「回答建议」旁的模型菜单",13,"bd",teal)
label(55,140,"如显示「获取模型」，可下载回答模型（约 2.50 GB）或选取已有文件。仅转写无需下载。",10.2)
section(183,'1','会前准备')
row(207,'试听','选求职面试或论文答辩，点「试用内置音频」。模型菜单里可查看本地模型信息。')
row(227,'添加资料','点「新聊天」，拖入文件或在「背景资料」粘贴文字。可选「联网分析」（见第 2 页）。','点「应用资料」，输入「我在项目中负责什么？」按 Enter，点「核对资料」查原文。')
row(263,'选择来源','在 Windows 11 上，听答会优先匹配腾讯会议等正在播放声音的应用。','「指定应用」把同一应用合并成一行。可搜索名称或展开「更多应用」。')
rule(292)
section(314,'2','收听与回答')
label(w-40,315,"结束时点「停止收听」",9.7,"cn",gray,True)
row(338,'开始收听','先取得参与者同意，确认活动规则允许，再核对来源并点「开始收听」。','默认识别提问，也可选「逐句回答」或「仅转写」。漏掉问题时，点击转写即可提问。')
row(374,'自动续接','停顿后，听答会根据前后措辞，判断 30 秒内的发言是否在补充上一问。','补充内容会合并重答，新回答出现前仍显示原答。新问题在「历史问题」中单列。')
rule(403)
section(425,'3','保存聊天与多轮问答')
label(w-40,426,"新聊天不沿用旧资料和问答    ·    听答不会用聊天记录训练模型",9.7,"cn",gray,True)
row(449,"自动保存","聊天栏的「自动保存」默认开启。关闭后可临时使用，或按 Ctrl + S 手动保存。","关闭后保留原存档，退出时丢弃未保存的更改。点「聊天」可切换或删除记录。")
row(485,"保存与恢复","听答用当前 Windows 账户加密保存转写、问答、草稿、已应用的资料和概览。","重启后可在本机模式下继续最后自动保存的聊天。收听、联网分析和 API 均需重新开启。")
row(521,"多轮追问","听答按相关性选取当前聊天的问答节选，本地最多 4 轮，API 最多 6 轮。","用 API 接着问时，可在「聊天」勾选「允许 API 参考恢复的问答」。仅本次有效。")
rule(550)
section(572,'4','隐身模式')
eye(139,559)
label(w-40,573,"窗口右上角的眼睛图标    Ctrl+Shift+H",9.7,"cn",gray,True)
row(596,"开启","点眼睛图标切换到置顶小窗。收听需手动开始，请先在会议软件中核对共享预览。","Windows 10 2004 起可请求排除主窗口。共享方式不同，仍可能看到窗口或黑块。")
row(632,"关闭","先停止屏幕共享，再点带斜线的眼睛，恢复原窗口大小和置顶状态。","若保护失效，听答会遮住问答并停止收听。重试成功后，需重新开始收听。")
key(73,675,"Ctrl + R","开始或停止收听")
key(326,675,"Ctrl + 滚轮","调整回答字号")
rect(40,694,w-80,88,"#F3F7FD",10)
label(55,714,"没有转写时，先看音量条",12,"bd",dark)
label(55,733,"若没有声音，请检查来源。使用「播放设备」时，请选择会议软件所用的扬声器或耳机。",10)
label(55,751,"指定应用也会收听其子进程。选浏览器可能收到其他标签页的声音，选播放设备则会收到其他应用的声音。",9.9)
label(55,769,"语音在本机转写，不打开麦克风，不保存录音。聊天存档不含 API 密钥。快捷键仅在听答窗口内生效。",9.9)
end(1)
header("项目资料、模型与联网分析","进阶设置")
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"只想查原文时，在「背景资料」勾选「仅依据资料回答」",13,"bd",teal)
label(55,140,"历史问句仅用于定位原文。项目事实以原文为准，找不到依据会提示。全程在本机处理，不调用模型。",10.2)
section(183,"1","一个项目用一个聊天")
row(207,"批量导入","按 Ctrl + N 新建聊天，再按 Ctrl + B 打开「项目资料」。可批量导入或拖入文件。","支持 PDF、DOCX、PPTX、XLSX、CSV、TXT、Markdown 和常见源码。")
row(243,"导入进度","在底部看进度或点「停止处理」。扫描件需先识别文字。点关键词可查原文。","每份最多 50 MB、80 万字，合计最多 200 份、500 万字。可另存项目为 .tingda。")
row(279,"项目概览","点「整理概览」时，模型只读选出的重点段落。提问时，听答还会回查原文。","点「用 API 整理」须单独确认。此次授权只用于整理概览，不影响后续提问。")
rule(308)
section(330,"2","在本地模型和 API 之间切换")
row(354,"接入 API","在「模型设置」选「API 模型」，填 Chat Completions 地址、模型 ID 和密钥。","地址可用 /v1 结尾。本机接口可不填密钥。「测试连接」只发固定测试语。")
row(390,"保存配置","勾选「在这台电脑上记住 API」，用当前 Windows 账户单独加密保存配置。","包括地址、模型、密钥和流式设置。取消勾选并应用后仅本次有效，旧配置会移除。")
row(426,"切换与删除","重启后默认用本机。在「回答建议」旁的下拉菜单选「本地模型」或「API 模型」。","切换会停止当前回答。点「模型设置」里的「删除配置」，所有聊天都会停用 API。")
row(462,"资料权限","需另勾选「允许 API 使用当前资料」。重启或更改资料后，外发需重新授权。","服务商可收到问题、相关转写、原文或网页片段及最多 6 轮问答节选，可能收费或留存。")
rule(491)
section(513,"3","联网分析")
label(w-40,514,"默认关闭    ·    网页仅缓存在当前聊天",9.7,"cn",gray,True)
row(537,"自动补查","在「项目资料」顶栏勾选「联网分析」，听答会自动补查原文没讲清的技术概念。","无需填词，每次最多查 8 个概念。提问时按需引用已有结果，不发起新搜索。")
row(573,"概念筛选","优先用本地模型判断。模型忙碌或未获 API 授权时，也能在本机按原文筛选。","无本地模型且已授权 API 时，点「应用资料」后才会发重点片段供 API 分析，可能收费。")
row(609,"查看出处","点开关旁的结果，展开术语查看网页出处。点「核对资料」可查本次回答的引用。","没有精确匹配时，结果可能标为「基础概念」。它只解释通用原理，项目做法请查原文。")
row(645,"离线与重试","无法联网时，部分常用术语有「内置参考」，提供解释和出处，本次未在线核实。","点「重试未完成项」，只补查未找到或仅有内置参考的词，保留已查到的网页。")
row(681,"隐私与缓存","检索站点可见短术语和 IP 地址。内部名称可能被误当成公开术语，请先脱敏。","关闭联网分析或退出听答会清除网页缓存。已保存的回答仍保留引用片段。")
rect(40,713,w-80,69,"#F3F7FD",10)
label(55,733,"阅读与外观",12,"bd",dark)
label(55,752,"在「外观」中预览浅色、深色或跟随系统，选择主题色、字体、行距、加粗和 14–34 号回答文字。",9.9)
label(55,770,"窗口透明度可调至 0%–65%。在普通模式按 Ctrl + 0 恢复不透明，按 Ctrl + M 切换精简窗口。",9.9)
end(2)
p.save()
doc=PdfReader(out)
assert len(doc.pages)==2
txt="\n".join(page.extract_text() for page in doc.pages)
assert all(word in txt for word in [
    "听答 1.5.exe","1.5.0","新聊天","隐身模式","眼睛图标","Ctrl+Shift+H","保存聊天","腾讯会议",
    "自动保存","默认开启","Ctrl + S","保留原存档","最后自动保存的聊天","聊天存档不含 API 密钥",
    "本地最多 4 轮","API 最多 6 轮","允许 API 参考恢复的问答","历史问句仅用于定位原文","训练模型","外发需重新授权",
    "停止收听","逐句回答","论文答辩","本地模型信息","指定应用","仅转写","音量条","仅依据资料","模型设置",
    "在这台电脑上记住 API","删除配置","用 API 整理","整理概览","联网分析","网页出处","IP 地址",
    "允许 API 使用当前资料","默认关闭","重试未完成项","无需填词","不发起新搜索",
    "最多查 8 个概念","基础概念","内置参考","未在线核实","保留已查到的网页",
    "批量导入","透明度","核对资料","导入进度","仅限非商业使用","yiyeservice@163.com","获取模型"
])
print(out, len(txt))

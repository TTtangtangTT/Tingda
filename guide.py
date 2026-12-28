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
p.setTitle("听答 1.10.0 · 面试与答辩助手快速上手")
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
    label(w-40,804,"听答  1.10.0       "+str(page)+" / 2",9.4,"bd",teal,True)
    p.showPage()
header('面试与答辩助手','快速上手')
rect(40,84,w-80,60,"#EBF3FF",10)
label(55,106,"打开「听答 1.10.exe」，点「回答」旁的下拉菜单切换本地或 API 模型",13,"bd",teal)
label(55,128,"如显示「获取模型」，可下载回答模型（约 2.50 GB）或选取已有文件。仅转写无需下载。",10.2)
section(168,'1','会前准备')
row(192,'试听','选求职面试或论文答辩，点「试听示例」。左边看转写，右边看回答。')
row(211,'添加资料','点加号或按 Ctrl + N 新建聊天。拖入文件，或点「资料」粘贴项目介绍。','点「应用资料」，在底部输入问题，按 Enter 或点向上箭头发送。点「来源」查原文。')
row(246,'选择来源','在 Windows 11 上，听答会优先匹配腾讯会议等正在播放声音的应用。','「指定应用」把同一应用合并成一行。可搜索名称或展开「更多应用」。')
rule(275)
section(297,'2','收听与回答')
key(238,297,"Ctrl + R","开始或停止收听")
key(405,297,"Ctrl + 滚轮","调整回答字号")
row(321,'开始收听','先取得参与者同意，确认活动规则允许，再核对来源并点「开始收听」。','默认识别提问，也可选「逐句回答」或「仅转写」。漏掉问题时，点击转写即可提问。')
row(356,'自动续接','对方停顿后又接着说，听答会根据前后措辞判断是否合并，最多回看 30 秒。','合并重答时，原答保留到新回答出现。点带数字的历史图标回看问题。')
row(391,"长发言","听答自动收集连续发言，通常最多约 1.2 万字。输入框最多可粘贴 16,384 字。","听答在本机筛选问题、资料和获准引用的前文。发言太长时只选相关片段。")
rule(419)
section(441,'3','模型分析与保存聊天')
label(w-40,442,"新聊天不沿用旧资料和问答    ·    听答不会用聊天记录训练模型",9.7,"cn",gray,True)
row(465,"模型分析","点齿轮打开「模型设置」。「模型分析」默认开启，本机 Qwen 可预读并提前起草。","关闭后暂停预读、起草和手动分析，仍会筛选原话。「智能提词」单独设置。")
row(500,"核对分析","点回答下方的蓝色状态，打开「本轮问题和上下文」。长发言可点「核对原话」。","手动提问还可核对「已提炼问题」「模型总结」。分析可能有误。隐身模式隐藏入口。")
row(535,"自动保存","点聊天名称可设置「自动保存」，默认开启。点保存图标或按 Ctrl + S 可手动保存。","关闭后保留原存档。新建聊天可临时使用，未保存的内容退出后丢弃。")
row(570,"恢复聊天","听答用当前 Windows 账户加密保存资料、概览、正式转写、问答和输入框草稿。","重启可继续最后自动保存的聊天。收听和联网需重新开启，外发需重新授权。")
rule(598)
section(620,'4','隐身模式')
eye(139,607)
label(w-40,621,"默认关闭    ·    点眼睛图标或按 Ctrl+Shift+H",9.7,"cn",gray,True)
row(644,"开启","切换到置顶浮窗后，收听仍需手动开始。请先在会议软件中核对共享预览。","Windows 10 2004 起可请求排除主窗口。共享方式不同，仍可能看到窗口或黑块。")
row(679,"关闭","先停止屏幕共享，再点带斜线的眼睛，恢复原窗口大小和置顶状态。","若保护失效，听答会遮住问答并停止收听。重试成功后，需重新开始收听。")
rect(40,710,w-80,72,"#F3F7FD",10)
label(55,730,"没有转写时，先看音量条，核对会议应用或扬声器、耳机",11.6,"bd",dark)
label(55,748,"指定应用也会收听其子进程，浏览器可能包含其他标签页。选播放设备还会收到其他应用的声音。",9.9)
label(55,766,"语音在本机转写，不打开麦克风，不保存录音。聊天存档不含 API 密钥。快捷键仅在听答窗口内生效。",9.9)

end(1)
header("项目资料、模型与联网","进阶设置")
rect(40,81,w-80,66,"#EBF3FF",10)
label(55,100,"收听时先在本机准备，等对方说完再显示回答",12.5,"bd",teal)
label(55,118,"短暂停顿时，转写稳定后才会起草。对方继续说就撤回。定稿文字和参考内容都没变时，才沿用临时稿。",9.9)
label(55,135,"临时转写和临时稿不存档、不发给 API。定稿后才向 API 请求回答，合并续说后会重新请求。",9.9)
section(166,"1","一个项目用一个聊天")
label(w-40,167,"「仅依据资料回答」只查本机原文，不调用模型或联网",9.7,"cn",gray,True)
row(190,"批量导入","按 Ctrl + N 新建聊天，再按 Ctrl + B 打开「项目资料」。可批量导入或拖入文件。","支持 PDF、DOCX、PPTX、XLSX、CSV、TXT、Markdown 和常见源码。")
row(225,"导入进度","在底部看进度或点「停止处理」。扫描件需先识别文字。点关键词可查原文。","每份最多 50 MB、80 万字，合计最多 200 份、500 万字。可另存项目为 .tingda。")
row(260,"项目概览","点「整理概览」时，模型只读选出的重点段落。提问时，听答还会回查原文。","点「用 API 整理」须单独确认。此次授权只用于整理概览，不影响后续提问。")
rule(288)
section(310,"2","模型设置与 API 授权")
label(w-40,311,"额外分析和重试可能收费，服务商可能留存文字",9.7,"cn",gray,True)
row(334,"接入 API","在「模型设置」可查本地模型信息。选「API 模型」，填服务地址、模型 ID 和密钥。","支持 Chat Completions，地址可用 /v1 结尾。「测试连接」只发固定测试语。")
row(369,"保存配置","勾选「在这台电脑上记住 API」单独加密保存配置。重启后默认用本机。","取消勾选并应用会移除旧配置。点「删除配置」，所有聊天都会停用 API。")
row(404,"手动提问","所选模型可一并提炼长发言、总结较早的问答，最多增加一次分析。","接口兼容性重试另计。分析超时或结果无效时，仍可根据本机筛出的片段回答。")
row(439,"资料与历史","需另勾选「允许 API 使用当前资料」。重启或更改资料后需重新授权。","恢复的问答默认不发。点聊天名称，勾选「允许 API 参考恢复的问答」才会按需发送。")
row(474,"发送与重试","API 可收到问题、长发言原话或片段、相关历史和总结，以及已授权的资料和网页。","上下文过长被拒时，听答会缩短历史重试一次。成功后点蓝色状态核对两次发送的片段。")
rule(502)
section(524,"3","问答联网与资料分析")
label(w-40,525,"默认关闭    ·    仅对当前聊天生效    ·    重新打开存档需再开启",9.7,"cn",gray,True)
row(546,"问答联网","点齿轮，在「模型设置」勾选「问答联网」并应用。点地球图标可关闭。","问题定稿后即可查预设词，无需填词。预设词和新词每题合计最多查 2 个。")
row(578,"智能提词","另勾「智能提词」，当前模型从问题原句选出新技术词，本机过滤后再查。","本机答完再提词，下题优先。API 回答显示后每题可另发一次问题片段，可能收费。")
row(610,"网页补充","回答不等网页。晚到的「网页补充」不改原答，点开查看网页出处，追问可复用。","提词时不附资料、历史问答或前后转写。「内置参考」本次未在线核实。")
row(642,"提前查资料","在「项目资料」勾选「联网分析」，每次最多查 8 个概念。","无本地模型且已授权 API 时，点「应用资料」后可发送重点片段供 API 分析，可能收费。")
row(674,"核对与重试","点「来源」或文件图标核对资料。「基础概念」只解释原理，项目做法请查原文。","点「重试未完成项」，只补查未找到或仅有内置参考的词，保留已查到的网页。")
row(706,"隐私与缓存","检索站点能看到词或对应页面和 IP 地址。内部名称可能被误选，涉密时请关闭。","听答不向检索站点发送整句问题、文件或密钥。网页缓存不存档，已保存的回答保留引用。")
rect(40,735,w-80,52,"#F3F7FD",10)
label(55,750,"阅读与外观",11.6,"bd",dark)
label(55,765,"点调色板选择浅色、深色或跟随系统，可调主题色、字体、行距和粗细。回答字号可选 14 到 34 号。",9.9)
label(55,780,"普通窗口可调整大小，点图钉可置顶。透明度可调至 0% 到 65%，按 Ctrl + 0 恢复不透明。",9.9)
end(2)
p.save()
doc=PdfReader(out)
assert len(doc.pages)==2
txt="\n".join(page.extract_text() for page in doc.pages)
assert all(word in txt for word in [
    "听答 1.10.exe","1.10.0","新聊天","隐身模式","眼睛图标","Ctrl+Shift+H","保存聊天","腾讯会议",
    "自动保存","默认开启","Ctrl + S","保留原存档","最后自动保存的聊天","聊天存档不含 API 密钥",
    "模型分析","已提炼问题","模型总结","允许 API 参考恢复的问答","只查本机原文","训练模型","外发需重新授权",
    "默认不发","长发言原话或片段","最多增加一次分析","缩短历史重试一次","接口兼容性重试另计",
    "1.2 万字","16,384 字","临时转写","本机 Qwen","隐身模式隐藏入口","预读","提前起草","不存档",
    "定稿","继续说","撤回","核对原话","本轮问题和上下文","超时或结果无效","手动提问","合并续说",
    "停止收听","逐句回答","论文答辩","本地模型信息","指定应用","仅转写","音量条","仅依据资料","模型设置",
    "在这台电脑上记住 API","删除配置","用 API 整理","整理概览","联网分析","网页出处","IP 地址",
    "允许 API 使用当前资料","默认关闭","重试未完成项","无需填词","问答联网","智能提词","问题原句","最多查 2 个","内部名称","回答不等网页","网页补充","地球图标",
    "最多查 8 个概念","基础概念","内置参考","未在线核实","保留已查到的网页",
    "批量导入","透明度","核对资料","试听示例","文件图标","来源","向上箭头","聊天名称","导入进度","仅限非商业使用","yiyeservice@163.com","获取模型"
])
print(out, len(txt))

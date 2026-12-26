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
def end(page):
    label(40,804,"仅限非商业使用    ·    点左上角「听答」查看许可    ·    yiyeservice@163.com",9.3,"cn",gray)
    label(w-40,804,"听答  1.2.0       "+str(page)+" / 2",9.4,"bd",teal,True)
    p.showPage()
header('面试与答辩助手','快速上手')
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"打开「听答 1.2.exe」，查看「回答建议」旁的模型按钮",13,"bd",teal)
label(55,140,"看到「获取模型」时，可下载回答模型（约 2.50 GB）或选取已有文件。仅转写无需下载。",10.2)
section(191,'1','会前准备')
row(219,'场景与模型','选求职面试或论文答辩，点「试用内置音频」试听。点「设置」可看本地模型信息。')
row(247,'补充资料','点「新聊天」，拖入文件或在「背景资料」中粘贴文字，再点「应用资料」。','每个聊天单独检索资料、提取关键词和准备回答。会前可先提问，核对原文。')
row(291,'自动匹配','在 Windows 11 上，听答会优先匹配腾讯会议等有音频活动的应用。','「指定应用」将同一应用合成一行。需要换来源时，可搜索或展开「更多应用」。')
rule(329)
section(358,'2','听到问题后')
row(387,'开始收听','获得参与者同意，确认活动规则允许后，核对来源并点「开始收听」。','应用有多路音频时，会优先匹配活跃且音量较高的一路。音量条会随播放声变化。')
row(431,'自动续接','停顿后最多回看 30 秒，依据前后措辞判断是补充条件还是新问题。','合并重答时先保留原答。默认识别提问，也可选「逐句回答」或「仅转写」。')
row(475,'查看记录','已合并的提问在「历史问题」中只占一条。结束时点「停止收听」。','临时聊天在退出后清除。需要下次打开时点「保存聊天」，有更改需再次保存。')
rule(510)
section(540,'3','隐身模式')
label(w-40,541,"主窗口右上方开关    Ctrl + Shift + H",9.7,"cn",gray,True)
row(568,"开启","切换到置顶浮窗，收听仍需手动开始。先在会议软件中检查共享预览。","Windows 10 2004 起可请求排除主窗口。共享方式不同，仍可能看到窗口或黑块。")
row(611,"关闭","先停止屏幕共享，再关掉开关，恢复原窗口和置顶状态。","若保护失效，听答会遮住问答并提示重试。此功能不改变接口授权或会议规则。")
key(73,660,"Ctrl + R","开始或停止收听")
key(326,660,"Ctrl + 滚轮","调整回答字号")
rect(40,683,w-80,96,"#F3F7FD",10)
label(55,704,"没有转写时，先看音量条",12,"bd",dark)
label(55,724,"若没有声音，请检查来源。使用「播放设备」时，请选择会议软件所用的扬声器或耳机。",10)
label(55,742,"指定应用会包含其子进程，浏览器可能包含多个标签页。播放设备模式会收到该设备上的其他声音。",9.9)
label(55,760,"默认在本机处理，不打开麦克风，不保存录音。键盘快捷键只在听答窗口内生效。",9.9)
end(1)
header("项目资料与问答","进阶设置")
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"用一个熟悉的问题，检查听答找到了哪份资料",13,"bd",teal)
label(55,140,"例如在主窗口输入「我在项目中负责哪一部分？」，按 Enter 发送，点「核对资料」检查原文。",10.2)
section(190,"1","一个项目用一个聊天")
row(218,"批量导入","Ctrl + N 新建聊天，Ctrl + B 打开背景资料。可批量导入文件，也可以直接拖入。","支持 PDF、DOCX、PPTX、XLSX、CSV、TXT、Markdown 和常见源码。")
row(261,"导入进度","底部显示当前文件和读取进度。建索引和归纳时显示用时，可点「停止处理」。","每份最多 50 MB、80 万字，合计最多 200 份、500 万字。扫描件需先识别文字。")
row(304,"检查概览","空闲时用本地模型归纳资料。点关键词可查原文。开始提问时优先准备回答。","索引和关键词留在当前聊天，不联网搜索，不训练模型。在「补充说明」中写入职责。")
row(347,"下次复用","Ctrl + S 加密保存资料、草稿、转写和问答，点「聊天」切换、重命名或删除。","保存的聊天只在当前 Windows 账户打开。只要资料时，可「另存项目」为 .tingda。")
rule(382)
section(411,"2","选择回答方式")
row(439,"默认模式","点「应用资料」后，手动提问和会议提问都会按问题查找相关原文。","模型可补充通用知识。只选取部分原文，可能漏掉信息。请核实数值、结论和经历。")
row(482,"仅依据资料","勾选后在本机摘取原文，不把提问发给模型。无匹配时提示缺少依据。","明确的同单位时延变化可显示差值和降幅，点「核对资料」查看计算过程。")
rule(518)
section(547,"3","接入外部 API（可选）")
row(575,"配置","在「设置」选「外部接口」，填写模型 ID 和密钥。可一键填入 DeepSeek。","填写完整的 Chat Completions 地址或以 /v1 结尾的地址。本机接口可不填密钥。")
row(618,"检测","「测试连接」只发固定测试语。服务不支持流式返回时，可关闭「流式输出」。","有资料时，需另勾选允许当前聊天使用外部接口。未勾选用本地模型或查原文。")
row(661,"发送范围","授权后发送问题、相关转写、原文和必要的上轮问答。归纳和重答可能计费。","「用 API 归纳」单独确认一次。语音留在本机。密钥和发送授权不写入聊天存档。")
rect(40,697,w-80,81,"#F3F7FD",10)
label(55,719,"阅读与外观",12,"bd",dark)
label(55,741,"在「外观」中预览浅色、深色或跟随系统，选择主题色、字体、行距、加粗和 14–34 号回答文字。",9.9)
label(55,760,"透明度为 0%–65%，作用于整个主窗口。保存后本机记住外观，取消则还原。Ctrl + 0 恢复不透明。",9.9)
end(2)
p.save()
doc=PdfReader(out)
assert len(doc.pages)==2
txt="\n".join(page.extract_text() for page in doc.pages)
assert all(word in txt for word in ["新聊天","隐身模式","保存聊天","腾讯会议","停止收听","论文答辩","本地模型信息","指定应用","仅转写","音量条","仅依据资料","API","批量导入","透明度","核对资料","导入进度","仅限非商业使用","yiyeservice@163.com","获取模型"])
print(out, len(txt))

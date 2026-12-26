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
    label(w-40,804,"听答  1.1.4       "+str(page)+" / 2",9.4,"bd",teal,True)
    p.showPage()
header('面试与答辩助手','快速上手')
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"打开「听答 1.1.exe」，查看「回答建议」旁的模型按钮",13,"bd",teal)
label(55,140,"看到「获取模型」时，可下载回答模型（约 2.50 GB）或选取已有文件。仅转写无需下载。",10.2)
section(191,'1','会前准备')
row(219,'场景与模型','选求职面试或论文答辩，点「试用内置音频」试听。点「设置」可看本地模型信息。')
row(247,'补充资料','在「背景资料」中批量导入文件或粘贴文字，再点「应用资料」。','可写明个人分工、技术方法和实测数据。导入和核对原文的步骤见第 2 页。')
row(291,'自动匹配','在 Windows 11 上，听答会优先匹配腾讯会议等有音频活动的应用。','「指定应用」将同一应用合成一行。需要换来源时，可搜索或展开「更多应用」。')
rule(329)
section(358,'2','听到问题后')
row(387,'开始收听','获得参与者同意，确认活动规则允许后，核对来源并点「开始收听」。','应用有多路音频时，会优先匹配活跃且音量较高的一路。音量条会随播放声变化。')
row(431,'自动续接','停顿后最多回看 30 秒，依据前后措辞判断是补充条件还是新问题。','合并重答时先保留原答。默认识别提问，也可选「逐句回答」或「仅转写」。')
row(475,'查看记录','已合并的提问在「历史问题」中只占一条。结束时点「停止收听」。','退出后不保留会话。需要留档时，请在关闭软件前选择「导出记录」。')
rule(510)
section(540,'3','常用快捷键')
label(w-40,541,"仅在听答窗口内生效",9.7,"cn",gray,True)
key(73,573,"Ctrl + R","开始或停止收听")
key(326,573,"Ctrl + J","立即断句")
key(73,602,"Ctrl + M","切换精简窗口")
key(326,602,"Ctrl + L","定位到提问框")
key(73,631,"Ctrl + B","打开项目资料")
key(326,631,"Ctrl + ,","调整外观和字体")
key(73,660,"Ctrl + 0","恢复不透明")
key(326,660,"Ctrl + 滚轮","调整回答字号")
rect(40,683,w-80,96,"#F3F7FD",10)
label(55,704,"没有转写时，先看音量条",12,"bd",dark)
label(55,724,"若没有声音，请检查来源。使用「播放设备」时，请选择会议软件所用的扬声器或耳机。",10)
label(55,742,"指定应用会包含其子进程，浏览器可能包含多个标签页。播放设备模式会收到该设备上的其他声音。",9.9)
label(55,760,"默认在本机处理，不打开麦克风，不保存录音。共享整个屏幕时，其他人可能看见听答窗口。",9.9)
end(1)
header("项目资料与问答","进阶设置")
rect(40,93,w-80,66,"#EBF3FF",10)
label(55,116,"用一个熟悉的问题，检查听答找到了哪份资料",13,"bd",teal)
label(55,140,"例如在主窗口输入「我在项目中负责哪一部分？」，按 Enter 发送，点「核对资料」检查原文。",10.2)
section(190,"1","整理一个项目的资料")
row(218,"批量导入","点「背景资料」→「批量导入文件」，按住 Ctrl 多选，或拖入文件。","支持 PDF、DOCX、PPTX、XLSX、CSV、TXT、Markdown 和常见源码。")
row(261,"导入进度","底部显示当前文件和读取进度。建索引和归纳时显示用时，可点「停止处理」。","每份最多 50 MB、80 万字，合计最多 200 份、500 万字。扫描件需先识别文字。")
row(304,"检查概览","导入后可查看跳过原因。已安装本地回答模型且空闲时，听答会自动归纳项目背景。","「查找原文」可预查相关片段。「补充说明」中可写明真实职责和特有术语。")
row(347,"下次复用","点「另存项目」保存 .tingda 文件，下次用同一 Windows 账户「打开项目」。","其中包含资料文字、文件名、概览和说明，不包含 API 密钥、录音和问答记录。")
rule(382)
section(411,"2","选择回答方式")
row(439,"默认模式","点「应用资料」后，手动提问和会议提问都会按问题查找相关原文。","模型可补充通用知识。只选取部分原文，可能漏掉信息。请核实数值、结论和经历。")
row(482,"仅依据资料","勾选后在本机摘取原文，不把提问发给模型。无匹配时提示缺少依据。","明确的同单位时延变化可显示差值和降幅，点「核对资料」查看计算过程。")
rule(518)
section(547,"3","接入外部 API（可选）")
row(575,"配置","在「设置」中选择「外部接口」，填模型名、API 密钥和兼容地址。","填写完整的 Chat Completions 地址或以 /v1 结尾的地址。本机接口可不填密钥。")
row(618,"检测","点「测试连接」发送一句测试语。成功后点「启用外部接口」。","模型设置和密钥仅本次运行有效。切换服务地址将清除已填密钥。")
row(661,"发送范围","仅发送问题、相关文字和必要的上一问答。合并重答会再次请求，可能另计费。","点「用 API 归纳」并确认后会发送抽取片段。语音留在本机，请先去除敏感信息。")
rect(40,697,w-80,81,"#F3F7FD",10)
label(55,719,"阅读与外观",12,"bd",dark)
label(55,741,"在「外观」中预览浅色、深色或跟随系统，选择主题色、字体、行距、加粗和 14–34 号回答文字。",9.9)
label(55,760,"透明度为 0%–65%，作用于整个主窗口。保存后本机记住外观，取消则还原。Ctrl + 0 恢复不透明。",9.9)
end(2)
p.save()
doc=PdfReader(out)
assert len(doc.pages)==2
txt="\n".join(page.extract_text() for page in doc.pages)
assert all(word in txt for word in ["使用","腾讯会议","停止收听","论文答辩","本地模型信息","指定应用","仅转写","音量条","仅依据资料","API","批量导入","透明度","核对资料","导入进度","仅限非商业使用","yiyeservice@163.com","获取模型"])
print(out, len(txt))

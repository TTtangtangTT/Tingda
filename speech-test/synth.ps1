$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Speech
$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
$voice.GetInstalledVoices() | ForEach-Object { $_.VoiceInfo.Name }
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo (16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
function Export-SynthesizedTestVoice {
    param([string]$Name, [string]$Text, [string]$Language = 'zh-CN')
    $voice.SelectVoice(($voice.GetInstalledVoices() | Where-Object { $_.VoiceInfo.Culture.Name -eq $Language } | Select-Object -First 1).VoiceInfo.Name)
    $voice.SetOutputToWaveFile((Join-Path $PSScriptRoot ($Name + '.wav')), $format)
    $voice.Speak($Text)
    $voice.SetOutputToNull()
}
Export-SynthesizedTestVoice voice '请问，你为什么选择这个研究方向？'
Export-SynthesizedTestVoice tech '如果数据库的查询速度突然变慢，你会怎样排查问题？'
Export-SynthesizedTestVoice short '为什么呢？'
Export-SynthesizedTestVoice long '这项研究在实验设计中加入了三个不同的变量，我们注意到部分结果和理论预期存在差异，你认为可能的原因是什么，你打算通过哪些额外的实验验证你的假设？'
Export-SynthesizedTestVoice english 'How do you improve the performance of a web application?' 'en-US'
$voice.Dispose()

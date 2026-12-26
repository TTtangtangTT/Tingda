(() => {
  "use strict";
  const query = selector => document.querySelector(selector);
  const audio = query("#audio");
  const player = query(".player");
  const toggle = query("#toggle");
  const waveform = query(".waveform");
  const seek = query("#seek");
  const transcript = query("#transcript");
  const full = transcript.textContent;
  const phrase = transcript.lastElementChild;
  const prefix = transcript.firstElementChild;
  const cut = prefix.textContent.length;
  const status = query("#status");
  const elapsed = query("#elapsed");
  const duration = 7.25;
  // Peak levels from the included 16 kHz example, including the pause after “为什么”.
  const levels = [3,16,18,17,23,28,13,3,3,3,3,3,11,22,18,14,16,9,22,17,27,28,14,16,7,22,24,14,24,19,24,20,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,3,8,22,16,8,15,35,42,32,11,33,26,18,16,9,17,20,16,15,3,3,3,3,3,3,3,3,3];
  const bars = levels.map(level => {
    const bar = document.createElement("i");
    bar.style.height = level + "px";
    waveform.appendChild(bar);
    return bar;
  });
  const times = [[0, "请问…"], [1.05, "请问，数据库…"], [1.83, "请问，数据库索引…"],
    [2.39, "请问，数据库索引为什么…"], [4.94, "请问，数据库索引为什么能…"],
    [5.3, "请问，数据库索引为什么能提高…"], [5.77, "请问，数据库索引为什么能提高查询…"],
    [6.53, full]];
  let started = false;
  let stage = "";
  function render() {
    const t = audio.currentTime;
    const done = audio.ended || t >= duration - 0.01;
    const pause = t >= 2.72 && t < 4.92;
    const message = !started ? "中途停顿 2.2 秒" : done ? "已合并为一个问题" : audio.paused ?
      "已暂停" : pause ? "等待对方说完" : t >= 4.92 ? "继续转写" : "正在转写";
    if (stage !== message) {
      status.textContent = message;
      stage = message;
    }
    let text = full;
    if (started && !done) for (const [start, fragment] of times) if (start <= t) text = fragment;
    if (transcript.textContent !== text) {
      prefix.textContent = text.slice(0, cut);
      phrase.textContent = text.slice(cut);
    }
    const label = !audio.paused ? "暂停播放" : done ? "重新播放示例提问" : "播放示例提问";
    if (toggle.title !== label) {
      toggle.title = label;
      toggle.setAttribute("aria-label", label);
    }
    toggle.classList.toggle("playing", !audio.paused);
    const sec = !started ? 7 : Math.min(7, Math.floor(t));
    elapsed.textContent = "0:0" + sec;
    seek.value = String(t);
    seek.setAttribute("aria-valuetext", t.toFixed(1) + " 秒，共 7.25 秒");
    bars.forEach((bar, i) => bar.classList.toggle("heard", (i + .5) / bars.length <= t / duration));
  }
  async function play() {
    if (audio.ended || audio.currentTime >= duration - .01) audio.currentTime = 0;
    try {
      started = true;
      await audio.play();
    } catch {
      if (audio.paused) {
        started = false;
        transcript.textContent = full;
        status.textContent = "无法播放，请查看下方文字";
      }
    }
  }
  toggle.addEventListener("click", () => audio.paused ? play() : audio.pause());
  seek.addEventListener("input", () => {
    started = true;
    audio.currentTime = Number(seek.value);
    render();
  });
  for (const name of ["timeupdate", "play", "pause", "ended", "seeked"]) {
    audio.addEventListener(name, render);
  }
  if (audio.canPlayType("audio/wav")) {
    audio.controls = false;
    player.hidden = false;
    render();
  }

  const steps = Array.from(document.querySelectorAll(".step"));
  const descriptions = [
    "导入第 2 份资料，读取到 17,850 行，总进度 54%",
    "在压测记录中找到响应时间从 430 毫秒降到 92 毫秒的原文",
    "听答桌面窗口中的转写、回答和深色外观设置",
    "本地模型名称、运行要求和文件校验结果"
  ];
  const preview = query("#preview");
  const shot = query("#shot");
  function showStep(link) {
    const i = steps.indexOf(link);
    steps.forEach(step => {
      const selected = step === link;
      step.classList.toggle("active", selected);
      if (selected) step.setAttribute("aria-current", "step");
      else step.removeAttribute("aria-current");
    });
    preview.href = link.href;
    preview.dataset.name = link.dataset.name;
    preview.setAttribute("aria-label", "放大查看" + link.dataset.name);
    shot.alt = descriptions[i];
    shot.classList.toggle("portrait", i === 3);
    shot.src = link.href;
  }
  for (const step of steps) {
    step.addEventListener("click", e => {
      if (e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
      e.preventDefault();
      showStep(step);
    });
    step.addEventListener("keydown", event => {
      if (!["ArrowDown", "ArrowUp", "ArrowRight", "ArrowLeft", " "].includes(event.key)) return;
      event.preventDefault();
      const inc = event.key === " " ? 0 : ["ArrowDown", "ArrowRight"].includes(event.key) ? 1 : -1;
      const next = steps[(steps.indexOf(step) + inc + steps.length) % steps.length];
      showStep(next);
      next.focus({preventScroll:true});
    });
  }
  document.documentElement.classList.add("enhanced");
  showStep(steps[0]);
  const dialog = query("dialog");
  if (dialog && dialog.showModal) {
    document.querySelectorAll("#preview, .open-image").forEach(link => {
      link.addEventListener("click", event => {
        if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
        event.preventDefault();
        const image = dialog.querySelector("img");
        image.src = link.href;
        image.alt = link === preview ? shot.alt : link.dataset.name;
        query("#photo-title").textContent = link.dataset.name;
        dialog.showModal();
      });
    });
    dialog.querySelector("button").addEventListener("click", () => dialog.close());
    dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
  }
})();

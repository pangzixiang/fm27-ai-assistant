const main = document.querySelector("main");
const view = new URLSearchParams(location.search).get("view");
if (
  ["squad", "tactics", "transfers", "decisions", "quality", "stories"].includes(
    view,
  )
) {
  const items = Array.from(main.querySelectorAll("tbody tr, main > details"));
  if (items.length > 2) {
    const form = document.createElement("form");
    const label = document.createElement("label");
    const input = document.createElement("input");
    input.type = "search";
    input.placeholder =
      view === "squad" ? "球员姓名或位置" : "日期、状态或关键词";
    label.append("筛选　", input);
    const output = document.createElement("output");
    output.setAttribute("aria-live", "polite");
    form.append(label, output);
    form.addEventListener("submit", (e) => e.preventDefault());
    input.addEventListener("input", () => {
      const query = input.value.trim().toLocaleLowerCase();
      for (const item of items)
        item.hidden = !item.textContent.toLocaleLowerCase().includes(query);
      output.textContent = query
        ? "匹配 " + items.filter((item) => !item.hidden).length + " 条"
        : "";
    });
    (main.querySelector("#tactic-history") || main.querySelector("h2"))?.after(form);
  }
}
for (const canvas of document.querySelectorAll("canvas[data-points]")) {
  const values = [0, ...JSON.parse(canvas.dataset.points)];
  const paint = () => {
    const width = Math.max(230, canvas.clientWidth),
      height = 110;
    const ratio = window.devicePixelRatio || 1;
    canvas.width = width * ratio;
    canvas.height = height * ratio;
    const ctx = canvas.getContext("2d");
    ctx.scale(ratio, ratio);
    const last = Math.max(1, ...values);
    ctx.strokeStyle = "#126660";
    ctx.lineWidth = 3;
    ctx.beginPath();
    values.forEach((v, i) => {
      const x = 8 + (i * (width - 58)) / (values.length - 1);
      const y = height - 12 - (v * (height - 35)) / last;
      if (i === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
    });
    ctx.stroke();
    ctx.fillStyle = "#174d69";
    ctx.font = "14px system-ui";
    ctx.fillText(
      values.at(-1) + " 分",
      width - 43,
      height - 6 - (values.at(-1) * (height - 35)) / last,
    );
  };
  new ResizeObserver(paint).observe(canvas);
}

const board = document.querySelector(".coaching-board");
if (board) {
  const slots = board.querySelector("[data-slot-choice]");
  const phases = board.querySelector("[data-phase-choice]");
  function showFormation() {
    for (const panel of board.querySelectorAll("[data-slot]")) {
      panel.hidden = panel.dataset.slot !== slots.value;
      for (const phase of panel.querySelectorAll("[data-phase]")) {
        phase.hidden = phase.dataset.phase !== phases.value;
      }
    }
  }
  slots.addEventListener("change", showFormation);
  phases.addEventListener("change", showFormation);
  showFormation();
  board.querySelector(".board-controls").hidden = false;
}

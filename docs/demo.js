// Plays what the app does: listen, turn speech into text, type it.
const messages = [
  ["are you coming tonight?", "Yes, I'll be there around eight. Should I bring anything?"],
  ["how do I get to your place?", "Take the number 9 tram and get off at the last stop. I'll meet you there."],
  ["masz chwilę jutro?", "Jasne, najlepiej po piętnastej. Zadzwoń, jak skończysz."],
];
const $ = id => document.getElementById(id);
const wait = ms => new Promise(done => setTimeout(done, ms));
const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;

const bars = Array.from({ length: 21 }, () => $("wave").appendChild(document.createElement("i")));
let run = 0;
let next = 0;

function show(state, text) {
  $("bar").dataset.state = state;
  if (text) $("status").textContent = text;
}

async function play() {
  const id = ++run; // a newer run stops this one
  const [question, answer] = messages[next++ % messages.length];
  $("question").textContent = question;
  $("typed").textContent = calm ? answer : "";
  if (calm) return show("done", "Done");

  show("listening", "Listening");
  for (let i = 0; i < 26; i++) {
    const loud = Math.random();
    bars.forEach((bar, n) => {
      const fromMiddle = Math.abs(n - 10) / 10;
      bar.style.height = 3 + 30 * loud * (1 - fromMiddle * 0.8) * (0.6 + Math.random() * 0.4) + "px";
    });
    await wait(90);
    if (id !== run) return;
  }
  show("working", "Writing it down");
  await wait(900);
  if (id !== run) return;
  show("done", "Done");
  for (const letter of answer) {
    $("typed").textContent += letter;
    await wait(14);
    if (id !== run) return;
  }
  await wait(1200);
  if (id === run) show("idle");
}

$("play").addEventListener("click", play);
play();

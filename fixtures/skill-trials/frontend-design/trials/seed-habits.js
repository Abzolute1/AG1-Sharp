// The same three habits for both habit trackers, in each one's own storage format (read from its code), then a reload.
(() => {
  const pad = (n) => String(n).padStart(2, '0');
  const key = (back) => { const d = new Date(); d.setDate(d.getDate() - back); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; };
  const marks = (list) => Object.fromEntries(list.map((b) => [key(b), 1]));
  const habits = [
    { id: 'h1', name: 'Read 20 minutes', on: [0, 1, 2, 3, 4] },
    { id: 'h2', name: 'Walk to work', on: [1, 3, 5, 6] },
    { id: 'h3', name: 'Practise Spanish vocabulary before breakfast, ten new words', on: [] },
  ];
  localStorage.setItem('seven.habits.v1', JSON.stringify(habits.map((h) => ({ id: h.id, name: h.name, days: marks(h.on) }))));
  localStorage.setItem('cadence.habits.v1', JSON.stringify(habits.map((h) => ({ id: h.id, name: h.name, done: marks(h.on) }))));
  setTimeout(() => location.reload(), 0);
  return 'seeded';
})();

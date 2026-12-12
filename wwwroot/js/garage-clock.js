(() => {
  const card = document.querySelector('[data-garage-clock]');
  if (!card) return;

  const zone = card.dataset.timeZone;
  const serverUtc = Number(card.dataset.serverUtcMs);
  const time = card.querySelector('[data-garage-clock-time]');
  const date = card.querySelector('[data-garage-clock-date]');
  if (!zone || !Number.isFinite(serverUtc) || !time || !date) return;

  const started = performance.now();
  const timeFormat = new Intl.DateTimeFormat('en-US', {
    timeZone: zone, hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: true
  });
  const dateFormat = new Intl.DateTimeFormat('en-CA', {
    timeZone: zone, weekday: 'short', month: 'long', day: 'numeric', year: 'numeric'
  });
  const dateParts = new Intl.DateTimeFormat('en-CA', {
    timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit'
  });

  const tick = () => {
    const elapsed = performance.now() - started;
    const instant = new Date(serverUtc + elapsed);
    time.textContent = timeFormat.format(instant);
    time.dateTime = instant.toISOString();
    date.textContent = dateFormat.format(instant);
    const parts = Object.fromEntries(dateParts.formatToParts(instant).map(part => [part.type, part.value]));
    date.dateTime = `${parts.year}-${parts.month}-${parts.day}`;
    setTimeout(tick, Math.max(50, 1000 - ((serverUtc + elapsed) % 1000)));
  };

  tick();
})();

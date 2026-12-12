(() => {
  'use strict';

  const clock = document.querySelector('[data-garage-clock]');
  if (!clock) return;

  const zone = clock.dataset.timeZone;
  const serverUtc = Number(clock.dataset.serverUtcMs);
  if (!zone || !Number.isFinite(serverUtc)) return;

  const started = performance.now();
  const formatter = new Intl.DateTimeFormat('en-CA', {
    timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hourCycle: 'h23'
  });
  let settingValue = false;

  const garageNow = () => {
    const parts = Object.fromEntries(formatter.formatToParts(new Date(serverUtc + performance.now() - started))
      .map(part => [part.type, part.value]));
    return { date: `${parts.year}-${parts.month}-${parts.day}`, time: `${parts.hour}:${parts.minute}` };
  };

  const addHour = value => {
    const result = new Date(`${value}:00Z`);
    result.setUTCHours(result.getUTCHours() + 1);
    return result.toISOString().slice(0, 16);
  };

  const endTime = value => {
    const [hours, minutes] = value.split(':').map(Number);
    const total = Math.min(hours * 60 + minutes + 60, 23 * 60 + 59);
    return `${String(Math.floor(total / 60)).padStart(2, '0')}:${String(total % 60).padStart(2, '0')}`;
  };

  const defaultValue = (input, now) => {
    const form = input.form;
    const name = input.name.toLowerCase();
    if (input.type === 'date') {
      if (name === 'estimatedreturndate' || name === 'enddate') {
        return form?.elements.namedItem(name === 'estimatedreturndate' ? 'StartDate' : 'startDate')?.value || now.date;
      }
      return now.date;
    }
    if (input.type === 'time') {
      if (name === 'endtime') return endTime(form?.elements.namedItem('StartTime')?.value || now.time);
      return now.time;
    }
    if (name === 'end' || name === 'scheduledend') {
      const startName = name === 'end' ? 'Start' : 'ScheduledStart';
      return addHour(form?.elements.namedItem(startName)?.value || `${now.date}T${now.time}`);
    }
    return `${now.date}T${now.time}`;
  };

  const setAutoValue = (input, value) => {
    settingValue = true;
    input.value = value;
    input.dataset.autoCurrent = 'true';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
    settingValue = false;
  };

  const fill = (root, refresh = false) => {
    const inputs = root.querySelectorAll('input[required][type="date"], input[required][type="time"], input[required][type="datetime-local"]');
    const now = garageNow();
    inputs.forEach(input => {
      if (input.disabled || input.readOnly || (input.value && !(refresh && input.dataset.autoCurrent === 'true'))) return;
      setAutoValue(input, defaultValue(input, now));
    });
  };

  document.addEventListener('input', event => {
    if (settingValue || !(event.target instanceof HTMLInputElement)) return;
    const start = event.target;
    delete start.dataset.autoCurrent;
    const endName = { StartDate: 'EstimatedReturnDate', StartTime: 'EndTime', ScheduledStart: 'ScheduledEnd', Start: 'End' }[start.name];
    const end = endName ? start.form?.elements.namedItem(endName) : null;
    if (end instanceof HTMLInputElement && end.dataset.autoCurrent === 'true') {
      setAutoValue(end, defaultValue(end, garageNow()));
    }
  }, true);

  fill(document);
  const observer = new MutationObserver(records => {
    records.forEach(record => {
      if (record.attributeName === 'open' && record.target instanceof HTMLDialogElement && record.target.open) {
        fill(record.target, true);
      }
    });
  });
  document.querySelectorAll('dialog').forEach(dialog => observer.observe(dialog, { attributes: true, attributeFilter: ['open'] }));
})();

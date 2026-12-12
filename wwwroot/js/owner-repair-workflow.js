(() => {
    let trigger;
    document.querySelectorAll('[data-approved-task]').forEach(select => {
        const form = select.closest('form');
        const order = form.elements.WorkOrderId;
        const mechanic = form.elements.EmployeeProfileId;
        const sync = () => {
            [...select.options].forEach(option => {
                if (!option.value) return;
                option.hidden = option.disabled = option.dataset.order !== order.value;
                if (option.disabled && option.selected) select.value = '';
            });
            form.elements.HourlyRate.value = select.selectedOptions[0]?.dataset.rate || '0';
        };
        order.addEventListener('change', sync);
        const syncMechanic = () => {
            if (Number(form.elements.ServiceEntryId?.value || 0) > 0) return;
            const mechanicId = order.selectedOptions[0]?.dataset.mechanicId;
            if (mechanicId && [...mechanic.options].some(option => option.value === mechanicId)) mechanic.value = mechanicId;
            else if (order.value) mechanic.value = '';
        };
        order.addEventListener('change', syncMechanic);
        select.addEventListener('change', sync);
        sync();
        syncMechanic();
    });
    document.addEventListener('click', event => {
        const opener = event.target.closest('[data-dialog-open]');
        if (opener) {
            const dialog = document.getElementById(opener.dataset.dialogOpen);
            if (dialog instanceof HTMLDialogElement) { trigger = opener; dialog.showModal(); }
        }
        if (event.target.closest('[data-dialog-close]')) event.target.closest('dialog')?.close();
        if (event.target.closest('[data-print-invoice]')) window.print();
    });
    document.querySelectorAll('dialog.repair-dialog').forEach(dialog => {
        dialog.addEventListener('close', () => {
            trigger?.focus();
            if (dialog.id === 'estimate-editor') {
                const url = new URL(window.location.href);
                if (url.searchParams.get('dialog') === 'estimate-editor') {
                    url.searchParams.delete('dialog');
                    history.replaceState(history.state, '', url.pathname + url.search + url.hash);
                }
            }
        });
    });
    if (new URLSearchParams(window.location.search).get('dialog') === 'estimate-editor') {
        document.getElementById('estimate-editor')?.showModal();
    }
    document.querySelectorAll('form[data-estimate-editor]').forEach(form => {
        const rows = form.querySelector('[data-estimate-lines]');
        const template = form.querySelector('template');
        const reindex = () => {
            const lines = [...rows.querySelectorAll('[data-estimate-line]')];
            lines.forEach((row, i) => {
                row.querySelectorAll('[data-field]').forEach(input => input.name = `Lines[${i}].${input.dataset.field}`);
            });
            const empty = form.querySelector('[data-estimate-lines-empty]');
            if (empty) empty.hidden = lines.length > 0;
            form.querySelector('button[type="submit"]').disabled = lines.length === 0;
        };
        const bindRemove = row => row.querySelector('[data-remove-line]')?.addEventListener('click', event => {
            event.preventDefault();
            row.remove();
            reindex();
            form.querySelector('[data-add-line]')?.focus();
        });
        const sync = row => {
            const part = row.querySelector('[data-field="LineType"]').value === 'Part';
            row.querySelector('[data-part-select]').hidden = !part;
            row.querySelector('[data-service-select]').hidden = part;
            row.querySelector('[data-field="PartId"]').disabled = !part;
            row.querySelector('[data-field="PartId"]').required = part;
            row.querySelector('[data-field="ServiceId"]').disabled = part;
            row.querySelector('[data-field="Quantity"]').step = part ? '1' : '.01';
        };
        form.addEventListener('click', event => {
            if (event.target.closest('[data-add-line]') && rows.children.length < 100) {
                rows.append(template.content.cloneNode(true)); reindex(); sync(rows.lastElementChild); bindRemove(rows.lastElementChild);
            }
        });
        form.addEventListener('change', event => {
            const row = event.target.closest('[data-estimate-line]');
            if (!row) return;
            if (event.target.dataset.field === 'LineType') sync(row);
            if (['PartId', 'ServiceId'].includes(event.target.dataset.field)) {
                const option = event.target.selectedOptions[0];
                if (option?.dataset.price) {
                    row.querySelector('[data-field="UnitPrice"]').value = option.dataset.price;
                    row.querySelector('[data-field="Description"]').value = option.textContent.trim();
                }
            }
        });
        rows.querySelectorAll('[data-estimate-line]').forEach(row => { sync(row); bindRemove(row); }); reindex();
    });
    document.querySelectorAll('.repair-dialog form').forEach(form => {
        const method = form.querySelector('[data-payment-method]');
        const amount = form.querySelector('[name="Amount"]');
        const tendered = form.querySelector('[data-cash-tendered]');
        const cashField = form.querySelector('[data-cash-payment]');
        const referenceField = form.querySelector('[data-payment-reference]');
        const change = form.querySelector('[data-cash-change]');
        if (!method || !amount || !tendered || !cashField || !referenceField || !change) return;
        const updateCash = () => {
            const isCash = method.value === 'Cash';
            cashField.hidden = !isCash;
            tendered.required = isCash;
            tendered.disabled = !isCash;
            tendered.min = amount.value || '0.01';
            referenceField.hidden = isCash;
            referenceField.querySelector('input').required = !isCash;
            const amountDue = Number(amount.value) || 0;
            const cashReceived = Number(tendered.value) || 0;
            change.hidden = !isCash || cashReceived < amountDue;
            change.textContent = `Change due: CA$${Math.max(0, cashReceived - amountDue).toFixed(2)}`;
        };
        method.addEventListener('change', updateCash);
        amount.addEventListener('input', updateCash);
        tendered.addEventListener('input', updateCash);
        updateCash();
    });
    document.querySelectorAll('[data-table-search]').forEach(input => input.addEventListener('searchcommit', event => {
        const table = document.getElementById(input.dataset.tableSearch);
        table?.querySelectorAll('tbody tr').forEach(row => row.hidden = !row.textContent.toLowerCase().includes(event.detail.value.toLowerCase()));
    }));
    document.querySelectorAll('dialog.repair-dialog form, .repair-page form').forEach(form => form.addEventListener('submit', () => {
        form.querySelectorAll('button[type="submit"]').forEach(button => { setTimeout(() => button.disabled = true, 0); });
    }));
    const auto = document.querySelector('[data-auto-dialog]')?.dataset.autoDialog;
    const dialog = auto && document.getElementById(auto);
    if (dialog instanceof HTMLDialogElement) dialog.showModal();
    const tick = () => document.querySelectorAll('[data-timer-seconds]').forEach(clock => {
        const base = Number(clock.dataset.timerSeconds);
        const start = Date.parse(clock.dataset.timerStart || '');
        const seconds = Math.max(0, Math.floor(base + (Number.isNaN(start) ? 0 : (Date.now() - start) / 1000)));
        clock.textContent = `${Math.floor(seconds / 3600).toString().padStart(2, '0')}:${Math.floor(seconds / 60 % 60).toString().padStart(2, '0')}:${(seconds % 60).toString().padStart(2, '0')}`;
    });
    tick(); setInterval(tick, 1000);
})();

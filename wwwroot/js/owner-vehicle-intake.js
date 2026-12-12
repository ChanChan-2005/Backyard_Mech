(() => {
    'use strict';
    document.addEventListener('click', event => {
        const open = event.target.closest('[data-intake-open]');
        if (open) {
            const dialog = document.getElementById(open.dataset.intakeOpen);
            dialog?.showModal();
            dialog?.dispatchEvent(new Event('intake:open'));
        }
        if (event.target.closest('[data-intake-close]')) event.target.closest('dialog')?.close();
    });
    document.querySelectorAll('dialog form').forEach(form => form.addEventListener('submit', () => {
        form.querySelectorAll('button:not([type="button"])').forEach(button => { button.disabled = true; });
    }));
    document.querySelector('dialog[data-intake-auto-open="true"]')?.showModal();
    const odometerForm = document.querySelector('form[data-previous-odometer]');
    if (odometerForm) {
        const reading = odometerForm.querySelector('[name="Odometer"]');
        const correction = odometerForm.querySelector('[data-odometer-correction]');
        const verified = odometerForm.querySelector('[name="AuthorityVerified"]');
        const reason = odometerForm.querySelector('[name="CorrectionReason"]');
        const updateCorrection = () => {
            const lower = /^[0-9]{1,7}$/.test(reading.value) && Number(reading.value) < Number(odometerForm.dataset.previousOdometer);
            correction.hidden = !lower;
            verified.required = lower;
            reason.required = lower;
            if (!lower) { verified.checked = false; reason.value = ''; }
        };
        reading.addEventListener('input', updateCorrection);
        updateCorrection();
    }
    document.querySelector('[data-intake-search]')?.addEventListener('searchcommit', event => {
        const query = event.detail.value.toLowerCase();
        document.querySelectorAll('[data-intake-row]').forEach(row => { row.hidden = !row.textContent.toLowerCase().includes(query); });
    });
})();

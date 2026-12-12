(() => {
    'use strict';
    const fields = ['CustomerId', 'Make', 'Model', 'Year', 'Color', 'LicensePlate', 'VIN', 'Odometer'];
    const vinLetters = 'ABCDEFGHJKLMNPRSTUVWXYZ';
    const vinValues = [1,2,3,4,5,6,7,8,1,2,3,4,5,7,9,2,3,4,5,6,7,8,9];
    const weights = [8,7,6,5,4,3,2,10,0,9,8,7,6,5,4,3,2];
    const validVin = vin => {
        if (!/^[A-HJ-NPR-Z0-9]{17}$/.test(vin)) return false;
        let sum = 0;
        for (let i = 0; i < 17; i++) {
            const index = vinLetters.indexOf(vin[i]);
            sum += (index < 0 ? Number(vin[i]) : vinValues[index]) * weights[i];
        }
        return vin[8] === (sum % 11 === 10 ? 'X' : String(sum % 11));
    };
    const plateValue = value => value.trim().replace(/ +/g, ' ').toUpperCase();
    const get = (form, key) => form.querySelector(`[name="${key}"], [name="Vehicle.${key}"]`);
    const show = (field, message) => {
        field.setCustomValidity(message);
        field.setAttribute('aria-invalid', String(!!message));
        const label = field.closest('label');
        if (!label) return;
        let error = label.querySelector('[data-vehicle-error]');
        if (!error) {
            error = document.createElement('small');
            error.dataset.vehicleError = '';
            error.className = 'vehicle-validation-error';
            label.append(error);
        }
        error.textContent = message;
        error.hidden = !message;
    };
    const validate = (form, field) => {
        const key = field.name.split('.').pop();
        let value = field.value;
        let message = '';
        if (key === 'LicensePlate') value = plateValue(value);
        if (key === 'VIN') value = value.trim().toUpperCase();
        if (key === 'CustomerId' && (!value || Number(value) <= 0)) {
            message = 'Choose an active customer.';
        } else if (['Make', 'Model'].includes(key)) {
            if (!value.trim() || value.trim().length > 50 || !/^[\p{L}\p{N} .,'&()/+\-]+$/u.test(value.trim()))
                message = `${key} is required; use up to 50 letters, numbers, spaces, or common punctuation.`;
        } else if (key === 'Year') {
            const maximum = Number(field.dataset.maxYear) || new Date().getFullYear() + 1;
            if (!/^[0-9]{4}$/.test(value) || Number(value) < 1900 || Number(value) > maximum)
                message = `Enter four digits from 1900 through ${maximum}.`;
        } else if (key === 'Color' && value.trim() && (value.trim().length > 30 || !/^[\p{L}]+(?:[ \-][\p{L}]+)*$/u.test(value.trim()))) {
            message = 'Use up to 30 letters, spaces, or hyphens.';
        } else if (key === 'LicensePlate' && (!value || value.length > 10 || (value.match(/[A-Z0-9]/g) || []).length > 8 || !/^[A-Z0-9]+(?:[ \-][A-Z0-9]+)*$/.test(value))) {
            message = 'Use up to 10 characters and eight letters or digits, with single internal spaces or hyphens.';
        } else if (key === 'VIN' && value !== form.dataset.originalVin && !validVin(value)) {
            message = 'Enter a valid 17-character VIN with the correct check digit.';
        } else if (key === 'Odometer' && value && !/^[0-9]{1,7}$/.test(value)) {
            message = 'Enter a whole number from 0 to 9,999,999 kilometres.';
        }
        show(field, message);
        return !message;
    };
    document.querySelectorAll('[data-vehicle-form]').forEach(form => {
        fields.forEach(key => {
            const field = get(form, key);
            if (!field) return;
            if (field.maxLength > 0 && ['Make', 'Model', 'Color', 'LicensePlate', 'VIN'].includes(key)) {
                const counter = document.createElement('small');
                counter.className = 'vehicle-character-counter';
                const label = field.closest('label');
                label?.append(counter);
                const update = () => counter.textContent = `${field.value.length} / ${field.maxLength}`;
                field.addEventListener('input', update);
                update();
            }
            field.addEventListener('input', () => {
                if (key === 'VIN' || key === 'LicensePlate') field.value = field.value.toUpperCase();
                if (field.getAttribute('aria-invalid') === 'true') validate(form, field);
            });
            if (key === 'CustomerId') field.addEventListener('change', () => validate(form, field));
            field.addEventListener('blur', () => {
                if (key === 'VIN') field.value = field.value.trim().toUpperCase();
                if (key === 'LicensePlate') field.value = plateValue(field.value);
                validate(form, field);
            });
        });
        form.addEventListener('submit', event => {
            const invalid = fields.map(key => get(form, key)).filter(Boolean).filter(field => !validate(form, field));
            if (invalid.length) {
                event.preventDefault();
                event.stopImmediatePropagation();
                invalid[0].focus();
            }
        }, true);
    });
})();

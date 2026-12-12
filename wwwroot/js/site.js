// Keep required-field markers consistent across page forms and dynamically opened modals.
(() => {
  'use strict';

  const markerSelector = '.required-marker, .modal-required-indicator';
  const fieldSelector = 'input[required]:not([type="hidden"]), select[required], textarea[required]';

  const captionFor = label => {
    if (label.hasAttribute('data-required-label')) return label;
    const declaredCaption = label.querySelector(':scope > [data-required-label]');
    if (declaredCaption) return declaredCaption;

    const textNode = [...label.childNodes].find(node =>
      node.nodeType === Node.TEXT_NODE && node.textContent.trim()
    );
    if (textNode) {
      const caption = document.createElement('span');
      caption.textContent = textNode.textContent.trim();
      label.replaceChild(caption, textNode);
      return caption;
    }

    return [...label.children].find(child =>
      !child.matches('input, select, textarea, button, small, svg') &&
      !child.querySelector('input, select, textarea, button') && child.textContent.trim()
    ) ?? null;
  };

  const hasRawMarker = caption => {
    const walker = document.createTreeWalker(caption, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) {
      if (walker.currentNode.parentElement?.closest(markerSelector)) continue;
      if (/\*+\s*$/.test(walker.currentNode.textContent || '')) return true;
    }
    return false;
  };

  const removeRawMarkers = caption => {
    const walker = document.createTreeWalker(caption, NodeFilter.SHOW_TEXT);
    const nodes = [];
    while (walker.nextNode()) {
      if (!walker.currentNode.parentElement?.closest(markerSelector)) nodes.push(walker.currentNode);
    }
    nodes.forEach(node => {
      node.textContent = (node.textContent || '').replace(/\s*\*+\s*$/, '');
    });
  };

  const synchronizeLabel = label => {
    const associatedField = label.control;
    const required = !!label.querySelector(fieldSelector) || !!associatedField?.required;
    const visiblyMarked = label.hasAttribute('data-required-label') ||
      !!label.querySelector('[data-required-label], .required-marker, .modal-required-indicator') ||
      [...label.childNodes].some(node => node.nodeType === Node.TEXT_NODE && /\*+\s*$/.test(node.textContent || '')) ||
      [...label.children].some(child => child.matches('span, strong, div') && /\*+\s*$/.test(child.textContent || ''));
    if (!required && !visiblyMarked) return;

    const caption = captionFor(label);
    if (!caption) return;
    const existing = [...caption.querySelectorAll(markerSelector)];
    if (existing.some(marker => !marker.hasAttribute('data-required-generated')) || hasRawMarker(caption)) {
      caption.dataset.requiredExplicit = 'true';
    }
    const explicit = caption.hasAttribute('data-required-label') || label.hasAttribute('data-required-label') ||
      caption.dataset.requiredExplicit === 'true';
    const shouldMark = required || explicit;
    const standardMarker = caption.querySelector(':scope > .required-marker');
    if (shouldMark && existing.length === 1 && standardMarker === existing[0] && !hasRawMarker(caption)) return;
    if (!shouldMark && existing.length === 0) return;

    existing.forEach(marker => marker.remove());
    removeRawMarkers(caption);
    if (!shouldMark) return;

    const marker = document.createElement('span');
    marker.className = 'required-marker';
    marker.dataset.requiredGenerated = 'true';
    marker.setAttribute('aria-hidden', 'true');
    marker.textContent = '*';
    caption.append(marker);
  };

  const scan = () => {
    document.querySelectorAll('form label').forEach(synchronizeLabel);
    document.querySelectorAll('form [data-required-label]:not(label)').forEach(caption => {
      if (caption.closest('label')) return;
      const marker = caption.querySelector(':scope > .required-marker');
      if (marker && !hasRawMarker(caption)) return;
      caption.querySelectorAll(markerSelector).forEach(existing => existing.remove());
      removeRawMarkers(caption);
      const indicator = document.createElement('span');
      indicator.className = 'required-marker';
      indicator.dataset.requiredGenerated = 'true';
      indicator.setAttribute('aria-hidden', 'true');
      indicator.textContent = '*';
      caption.append(indicator);
    });
  };

  const start = () => {
    scan();
    let scheduled = false;
    const schedule = () => {
      if (scheduled) return;
      scheduled = true;
      queueMicrotask(() => { scheduled = false; scan(); });
    };
    new MutationObserver(records => {
      if (records.some(record => record.type === 'attributes' || [...record.addedNodes].some(node =>
        node.nodeType === Node.ELEMENT_NODE &&
        (node.matches('form, label, [data-required-label]') || node.querySelector('form label, [data-required-label]'))
      ))) schedule();
    }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['required'] });
  };

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start);
  else start();
})();

(function () {
  'use strict';

  // Thin phone picker. It only draws the field and shows what the API answers:
  // the country list, dial-code detection, digit rules, formatting and E.164 all
  // live in /api/phone/*, and the form submit sends { country, number } as typed.
  const instances = new WeakMap();
  const roots = new Set();
  let cssInjected = false;
  let documentClickAttached = false;
  let catalogPromise = null;

  function loadCatalog() {
    if (!catalogPromise) {
      catalogPromise = fetch('/api/phone/countries')
        .then(r => (r.ok ? r.json() : null))
        .catch(() => null)
        .then(data => data || { defaultCountry: 'SA', countries: [] });
    }
    return catalogPromise;
  }

  async function parse(value, country) {
    try {
      const r = await fetch('/api/phone/parse', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ value, country })
      });
      return r.ok ? r.json() : null;
    } catch {
      return null;
    }
  }

  function injectCss() {
    if (cssInjected || !document.head) return;
    cssInjected = true;
    const style = document.createElement('style');
    style.id = 'guestgate-phone-input-style';
    style.textContent = `
      .gg-phone-field {
        --gg-phone-bg: var(--color-background-primary, var(--badge, #fff));
        --gg-phone-bg-soft: var(--color-background-secondary, var(--accent, #f8fafc));
        --gg-phone-text: var(--color-text-primary, var(--ink, #111827));
        --gg-phone-muted: var(--color-text-secondary, var(--muted, #6b7280));
        --gg-phone-border: var(--color-border-tertiary, var(--stroke, #d0d7e2));
        --gg-phone-focus: var(--color-border-info, #0d6efd);
        --gg-phone-focus-bg: var(--color-background-info, rgba(13, 110, 253, .12));
        --gg-phone-success: var(--color-text-success, #198754);
        --gg-phone-warning: var(--color-text-warning, #d97706);
        --gg-phone-info: var(--color-text-info, #0d6efd);
        position: relative;
        width: 100%;
        display: block;
        direction: ltr;
        margin-bottom: .35rem;
      }
      .gg-phone-wrapper {
        display: flex;
        align-items: stretch;
        width: 100%;
        min-height: 46px;
        background: var(--gg-phone-bg);
        border: 1px solid var(--gg-phone-border);
        border-radius: .75rem;
        overflow: hidden;
        transition: border-color .15s ease, box-shadow .15s ease, background .15s ease;
      }
      .gg-phone-field.is-focused .gg-phone-wrapper {
        border-color: var(--gg-phone-focus);
        box-shadow: 0 0 0 3px var(--gg-phone-focus-bg);
      }
      .gg-phone-field.readonly .gg-phone-wrapper {
        opacity: .82;
        border-style: dashed;
      }
      .gg-phone-trigger {
        display: flex;
        align-items: center;
        gap: 8px;
        min-width: 110px;
        padding: 0 12px;
        border: 0;
        border-right: 1px solid var(--gg-phone-border);
        background: transparent;
        color: var(--gg-phone-text);
        cursor: pointer;
        font: inherit;
        font-size: 15px;
        transition: background .15s ease;
      }
      .gg-phone-trigger:hover { background: var(--gg-phone-bg-soft); }
      .gg-phone-trigger:disabled { cursor: default; opacity: .7; }
      .gg-phone-flag { font-size: 18px; line-height: 1; transition: transform .18s ease; }
      .gg-phone-dial { font-weight: 600; font-variant-numeric: tabular-nums; }
      .gg-phone-chevron { color: var(--gg-phone-muted); font-size: 13px; margin-inline-start: auto; }
      .gg-phone-input {
        flex: 1 1 auto;
        min-width: 0;
        height: 46px;
        padding: 0 14px;
        border: 0 !important;
        outline: 0 !important;
        box-shadow: none !important;
        background: transparent !important;
        color: var(--gg-phone-text);
        font: inherit;
        font-size: 15px;
        direction: ltr;
      }
      .gg-phone-input::placeholder { color: var(--gg-phone-muted); opacity: .85; }
      .gg-phone-clear {
        display: none;
        align-items: center;
        justify-content: center;
        width: 38px;
        border: 0;
        background: transparent;
        color: var(--gg-phone-muted);
        cursor: pointer;
        font-size: 18px;
      }
      .gg-phone-clear.is-visible { display: flex; }
      .gg-phone-dropdown {
        display: none;
        position: absolute;
        left: 0;
        right: 0;
        top: calc(100% + 6px);
        z-index: 10000;
        max-height: 320px;
        overflow: hidden;
        flex-direction: column;
        background: var(--gg-phone-bg);
        color: var(--gg-phone-text);
        border: 1px solid var(--gg-phone-border);
        border-radius: .75rem;
        box-shadow: 0 12px 30px rgba(15, 23, 42, .16);
      }
      .gg-phone-field.is-open .gg-phone-dropdown { display: flex; }
      .gg-phone-search-row {
        display: flex;
        align-items: center;
        gap: 8px;
        padding: 8px 10px;
        border-bottom: 1px solid var(--gg-phone-border);
      }
      .gg-phone-search-icon { color: var(--gg-phone-muted); font-size: 14px; }
      .gg-phone-search {
        flex: 1;
        min-width: 0;
        border: 0 !important;
        outline: 0 !important;
        background: transparent !important;
        color: var(--gg-phone-text);
        box-shadow: none !important;
        font: inherit;
        font-size: 14px;
        direction: auto;
      }
      .gg-phone-list { overflow-y: auto; max-height: 270px; }
      .gg-phone-country {
        display: flex;
        align-items: center;
        gap: 10px;
        width: 100%;
        padding: 9px 12px;
        border: 0;
        background: transparent;
        color: var(--gg-phone-text);
        cursor: pointer;
        text-align: right;
        font: inherit;
        font-size: 14px;
        transition: background .1s ease;
      }
      .gg-phone-country:hover,
      .gg-phone-country.is-active { background: var(--gg-phone-bg-soft); }
      .gg-phone-country-flag { font-size: 18px; line-height: 1; }
      .gg-phone-country-name {
        flex: 1;
        min-width: 0;
        text-align: right;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
      }
      .gg-phone-country-dial {
        direction: ltr;
        color: var(--gg-phone-muted);
        font-variant-numeric: tabular-nums;
      }
      .gg-phone-empty { padding: 16px; text-align: center; color: var(--gg-phone-muted); font-size: 13px; }
      .gg-phone-status {
        min-height: 18px;
        margin: 8px 0 0;
        color: var(--gg-phone-muted);
        font-size: 13px;
        direction: rtl;
        text-align: start;
      }
      .gg-phone-status.success { color: var(--gg-phone-success); }
      .gg-phone-status.warning { color: var(--gg-phone-warning); }
      .gg-phone-status.info { color: var(--gg-phone-info); }
      .gg-phone-field[data-hide-status="1"] .gg-phone-status { display: none; }
    `;
    document.head.appendChild(style);
  }

  function attachDocumentClick() {
    if (documentClickAttached) return;
    documentClickAttached = true;
    document.addEventListener('click', (event) => {
      for (const root of roots) {
        if (!root.contains(event.target)) closeDropdown(root);
      }
    });
  }

  function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  function findInstance(element) {
    if (!element) return null;
    if (instances.has(element)) return instances.get(element);
    const root = element.closest && element.closest('[data-guestgate-phone="1"]');
    return root && instances.has(root) ? instances.get(root) : null;
  }

  function setCountry(inst, country) {
    if (!country) return;
    inst.country = country.code || country.country;
    inst.flagEl.textContent = country.flag || '';
    inst.dialEl.textContent = '+' + (country.dial || '');
  }

  const STATUS_CLASS = { valid: 'success', info: 'info', too_long: 'warning' };

  function showResult(inst, result) {
    inst.last = result;
    inst.clearBtn.classList.toggle('is-visible', !!inst.input.value.trim() && !inst.readOnly);
    inst.statusMsg.textContent = (result && result.message) || '';
    inst.statusMsg.className = 'gg-phone-status' + (result && STATUS_CLASS[result.status] ? ' ' + STATUS_CLASS[result.status] : '');
  }

  // Asks the API about the current text. `settle` = also rewrite the box with the
  // server's display form (used on blur and when a +/00 prefix picked the country).
  async function refresh(inst, settle) {
    const seq = ++inst.seq;
    const result = await parse(inst.input.value, inst.country);
    if (!result || seq !== inst.seq) return;
    setCountry(inst, result);
    if ((settle || result.countryDetected) && result.status !== 'unknown_country' && result.status !== 'empty') {
      inst.input.value = result.display;
    }
    showResult(inst, result);
  }

  function scheduleRefresh(inst) {
    clearTimeout(inst.timer);
    inst.clearBtn.classList.toggle('is-visible', !!inst.input.value.trim() && !inst.readOnly);
    inst.timer = setTimeout(() => refresh(inst, false), 250);
  }

  async function renderList(inst, filter) {
    const catalog = await loadCatalog();
    const f = String(filter || '').trim().toLowerCase();
    inst.listEl.textContent = '';
    const filtered = catalog.countries.filter(c => !f || c.search.includes(f));

    if (!filtered.length) {
      inst.listEl.appendChild(el('div', 'gg-phone-empty', 'No results found'));
      return;
    }

    const frag = document.createDocumentFragment();
    for (const c of filtered) {
      const row = el('button', 'gg-phone-country' + (c.code === inst.country ? ' is-active' : ''));
      row.type = 'button';
      row.appendChild(el('span', 'gg-phone-country-flag', c.flag));
      row.appendChild(el('span', 'gg-phone-country-name', c.name));
      row.appendChild(el('span', 'gg-phone-country-dial', '+' + c.dial));
      row.addEventListener('click', () => {
        setCountry(inst, c);
        closeDropdown(inst.root);
        inst.input.focus();
        refresh(inst, false);
      });
      frag.appendChild(row);
    }
    inst.listEl.appendChild(frag);
  }

  function openDropdown(root) {
    const inst = findInstance(root);
    if (!inst || inst.readOnly) return;
    for (const other of roots) { if (other !== inst.root) closeDropdown(other); }
    inst.root.classList.add('is-open');
    inst.searchInput.value = '';
    renderList(inst, '');
    setTimeout(() => inst.searchInput.focus(), 40);
  }

  function closeDropdown(root) {
    const inst = findInstance(root);
    if (inst) inst.root.classList.remove('is-open');
  }

  // field = a server FormFieldView ({ key, readOnly, placeholder, phone }).
  function createInput(field, options) {
    injectCss();
    attachDocumentClick();

    const opts = options || {};
    const initial = field.phone || {};
    const root = el('div', 'gg-phone-field');
    root.dataset.guestgatePhone = '1';
    root.dataset.field = field.key;
    root.setAttribute('dir', 'ltr');

    const wrapper = el('div', 'gg-phone-wrapper');
    root.appendChild(wrapper);

    const trigger = el('button', 'gg-phone-trigger');
    trigger.type = 'button';
    trigger.setAttribute('aria-label', 'Select country');
    const flagEl = el('span', 'gg-phone-flag');
    const dialEl = el('span', 'gg-phone-dial');
    const chev = el('span', 'gg-phone-chevron', '▾');
    chev.setAttribute('aria-hidden', 'true');
    trigger.append(flagEl, dialEl, chev);
    wrapper.appendChild(trigger);

    const input = el('input', 'gg-phone-input' + (opts.className ? ' ' + opts.className : ''));
    input.type = 'tel';
    input.inputMode = 'tel';
    input.autocomplete = 'tel';
    input.name = field.key;
    input.placeholder = field.placeholder || '';
    input.value = initial.display || '';
    wrapper.appendChild(input);

    const clearBtn = el('button', 'gg-phone-clear', '×');
    clearBtn.type = 'button';
    clearBtn.setAttribute('aria-label', 'Clear');
    wrapper.appendChild(clearBtn);

    const dropdown = el('div', 'gg-phone-dropdown');
    const searchRow = el('div', 'gg-phone-search-row');
    const searchIcon = el('span', 'gg-phone-search-icon', '⌕');
    searchIcon.setAttribute('aria-hidden', 'true');
    const searchInput = el('input', 'gg-phone-search');
    searchInput.type = 'text';
    searchInput.placeholder = 'ابحث عن دولة... / Search country';
    searchRow.append(searchIcon, searchInput);
    const listEl = el('div', 'gg-phone-list');
    dropdown.append(searchRow, listEl);
    root.appendChild(dropdown);

    const statusMsg = el('p', 'gg-phone-status');
    root.appendChild(statusMsg);

    const inst = {
      root, trigger, flagEl, dialEl, input, clearBtn, searchInput, listEl, statusMsg,
      country: null, defaultCountry: initial.country || null, readOnly: !!field.readOnly, last: null, seq: 0, timer: null
    };
    instances.set(root, inst);
    roots.add(root);
    setCountry(inst, initial);
    showResult(inst, field.phone || null);

    trigger.addEventListener('click', (event) => {
      event.preventDefault();
      event.stopPropagation();
      root.classList.contains('is-open') ? closeDropdown(root) : openDropdown(root);
    });
    dropdown.addEventListener('click', event => event.stopPropagation());
    searchInput.addEventListener('input', () => renderList(inst, searchInput.value));

    input.addEventListener('input', () => scheduleRefresh(inst));
    input.addEventListener('focus', () => root.classList.add('is-focused'));
    input.addEventListener('blur', () => {
      root.classList.remove('is-focused');
      clearTimeout(inst.timer);
      if (input.value.trim()) refresh(inst, true);
    });

    clearBtn.addEventListener('click', async () => {
      input.value = '';
      inst.seq++;
      const catalog = await loadCatalog();
      const fallback = inst.defaultCountry || catalog.defaultCountry;
      setCountry(inst, catalog.countries.find(c => c.code === fallback) || initial);
      showResult(inst, null);
      input.focus();
    });

    if (inst.readOnly) {
      input.readOnly = true;
      trigger.disabled = true;
      clearBtn.disabled = true;
      root.classList.add('readonly');
    }
    return root;
  }

  // What the form submits: the raw text and the selected country; the API does the rest.
  function getValue(element) {
    const inst = findInstance(element);
    return inst ? { country: inst.country, number: inst.input.value } : null;
  }

  // Best human-readable value (the server's E.164 once it has seen the number).
  function getDisplayValue(element) {
    const inst = findInstance(element);
    if (!inst) return '';
    return (inst.last && inst.last.e164) || inst.input.value;
  }

  // ---- Country picker -------------------------------------------------------
  // Same searchable list as the phone field (/api/phone/countries); the value is the
  // ISO 3166 alpha-2 code ("SA") kept in a hidden input, so collectForm reads it as is.
  // field = a server FormFieldView ({ key, readOnly, placeholder, value }).
  function createCountry(field, options) {
    injectCss();
    attachDocumentClick();

    const opts = options || {};
    const root = el('div', 'gg-phone-field gg-country-field');
    root.dataset.guestgateCountry = '1';

    const hidden = el('input');
    hidden.type = 'hidden';
    hidden.name = field.key;
    hidden.dataset.field = field.key;
    hidden.value = field.value || '';

    const wrapper = el('div', 'gg-phone-wrapper' + (opts.className ? ' ' + opts.className : ''));
    const trigger = el('button', 'gg-phone-trigger');
    trigger.type = 'button';
    trigger.style.flex = '1 1 auto';
    trigger.style.borderRight = '0';
    const flagEl = el('span', 'gg-phone-flag');
    const nameEl = el('span', 'gg-phone-dial');
    nameEl.style.fontWeight = '500';
    const chev = el('span', 'gg-phone-chevron', '▾');
    trigger.append(flagEl, nameEl, chev);
    wrapper.appendChild(trigger);
    root.append(wrapper, hidden);

    const dropdown = el('div', 'gg-phone-dropdown');
    const searchRow = el('div', 'gg-phone-search-row');
    const searchInput = el('input', 'gg-phone-search');
    searchInput.type = 'text';
    searchInput.placeholder = 'ابحث عن دولة... / Search country';
    searchRow.append(el('span', 'gg-phone-search-icon', '⌕'), searchInput);
    const listEl = el('div', 'gg-phone-list');
    dropdown.append(searchRow, listEl);
    root.appendChild(dropdown);

    const placeholder = field.placeholder || 'اختر الدولة / Choose a country';
    const readOnly = !!field.readOnly;

    function show(country) {
      hidden.value = country ? country.code : '';
      flagEl.textContent = country ? country.flag : '🌐';
      nameEl.textContent = country ? `${country.name} - ${country.nameEn} (${country.code})` : placeholder;
      hidden.dispatchEvent(new Event('change', { bubbles: true }));
    }

    async function render(filter) {
      const catalog = await loadCatalog();
      const f = String(filter || '').trim().toLowerCase();
      listEl.textContent = '';
      const filtered = catalog.countries.filter(c => !f || c.search.includes(f));
      if (!filtered.length) {
        listEl.appendChild(el('div', 'gg-phone-empty', 'No results found'));
        return;
      }
      const frag = document.createDocumentFragment();
      for (const c of filtered) {
        const row = el('button', 'gg-phone-country' + (c.code === hidden.value ? ' is-active' : ''));
        row.type = 'button';
        row.appendChild(el('span', 'gg-phone-country-flag', c.flag));
        row.appendChild(el('span', 'gg-phone-country-name', `${c.name} - ${c.nameEn}`));
        row.appendChild(el('span', 'gg-phone-country-dial', c.code));
        row.addEventListener('click', () => {
          show(c);
          root.classList.remove('is-open');
        });
        frag.appendChild(row);
      }
      listEl.appendChild(frag);
    }

    const inst = { root, readOnly };
    instances.set(root, inst);
    roots.add(root);

    trigger.addEventListener('click', (event) => {
      event.preventDefault();
      event.stopPropagation();
      if (readOnly) return;
      if (root.classList.contains('is-open')) { root.classList.remove('is-open'); return; }
      for (const other of roots) { if (other !== root) other.classList.remove('is-open'); }
      root.classList.add('is-open');
      searchInput.value = '';
      render('');
      setTimeout(() => searchInput.focus(), 40);
    });
    dropdown.addEventListener('click', event => event.stopPropagation());
    searchInput.addEventListener('input', () => render(searchInput.value));

    if (readOnly) {
      trigger.disabled = true;
      root.classList.add('readonly');
    }

    // the label of the initial code, once the list has loaded (read it before the first draw clears it)
    const initialCode = String(field.value || '').toUpperCase();
    show(null);
    if (initialCode) {
      hidden.value = initialCode;
      loadCatalog().then(catalog => show(catalog.countries.find(c => c.code === initialCode) || null));
    }
    return root;
  }

  window.GuestGatePhone = { createInput, getValue, getDisplayValue, createCountry };
})();

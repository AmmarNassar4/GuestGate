(function () {
  'use strict';

  // Shared helpers for the kiosk, mobile and consent pages. The pages stay thin:
  // the API decides what is shown, validates every input and renders documents;
  // this file only draws what it is given and sends back what the guest entered.

  // fetch wrapper: always resolves to { ok, status, data, error }.
  async function api(url, options) {
    const opts = Object.assign({ cache: 'no-store' }, options || {});
    if (opts.json !== undefined) {
      opts.method = opts.method || 'POST';
      opts.headers = Object.assign({ 'Content-Type': 'application/json' }, opts.headers);
      opts.body = JSON.stringify(opts.json);
      delete opts.json;
    }

    let res;
    try { res = await fetch(url, opts); }
    catch { return { ok: false, status: 0, data: null, error: 'Network error. Please try again.' }; }

    let data = null;
    const text = await res.text().catch(() => '');
    if (text) { try { data = JSON.parse(text); } catch { data = null; } }
    return { ok: res.ok, status: res.status, data, error: (data && data.error) || (res.ok ? null : 'Error ' + res.status) };
  }

  function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined && text !== null) node.textContent = text;
    return node;
  }

  // ---- Forms ---------------------------------------------------------------
  // `fields` come straight from the API (GuestFormSchema): input kind, label,
  // options, read-only state and value are already decided there.
  // theme = CSS classes for the page: { field(f), label, input, select, textarea, hint, error, readonly, invalid }
  function renderForm(host, fields, theme) {
    host.innerHTML = '';
    const form = host.closest('form');
    if (form) form.noValidate = true; // the API validates

    for (const f of fields || []) {
      const wrap = el('div', theme.field ? theme.field(f) : '');
      wrap.dataset.fieldWrap = f.key;
      wrap.appendChild(el('label', theme.label, f.label));

      let input;
      if (f.input === 'phone' && window.GuestGatePhone) {
        input = window.GuestGatePhone.createInput(f, { className: theme.input });
      } else if (f.input === 'country' && window.GuestGatePhone && window.GuestGatePhone.createCountry) {
        // searchable country list; the hidden input inside carries data-field = ISO-2 code
        input = window.GuestGatePhone.createCountry(f, { className: theme.input });
      } else if (f.input === 'select') {
        input = el('select', theme.select);
        for (const o of f.options || []) {
          const opt = el('option', null, o.text);
          opt.value = o.value;
          input.appendChild(opt);
        }
      } else if (f.input === 'textarea') {
        input = el('textarea', theme.textarea);
        input.rows = 4;
      } else {
        input = el('input', theme.input);
        input.type = f.input === 'phone' ? 'tel' : f.input;
        if (f.input === 'email') input.inputMode = 'email';
      }

      if (!input.dataset.guestgatePhone && !input.dataset.guestgateCountry) {
        input.name = f.key;
        input.dataset.field = f.key;
        if (f.placeholder) input.placeholder = f.placeholder;
        input.value = f.value == null ? '' : f.value;
        if (f.readOnly) {
          if (input.tagName === 'SELECT') input.disabled = true; else input.readOnly = true;
          if (theme.readonly) input.classList.add(theme.readonly);
        }
      }
      wrap.appendChild(input);

      if (f.hint) wrap.appendChild(el('div', theme.hint, f.hint));
      const error = el('div', theme.error);
      error.dataset.errorFor = f.key;
      wrap.appendChild(error);
      host.appendChild(wrap);
    }
  }

  // Raw values as entered. `display` = human-readable copy (phones as E.164).
  function collectForm(host, display) {
    const data = {};
    host.querySelectorAll('[data-field]').forEach(node => {
      const key = node.dataset.field;
      if (node.dataset.guestgatePhone === '1') {
        data[key] = display ? window.GuestGatePhone.getDisplayValue(node) : window.GuestGatePhone.getValue(node);
      } else {
        data[key] = node.value;
      }
    });
    return data;
  }

  function showFormErrors(host, errors, theme) {
    host.querySelectorAll('[data-error-for]').forEach(node => {
      const message = (errors && errors[node.dataset.errorFor]) || '';
      node.textContent = message;
      const input = host.querySelector(`[data-field="${CSS.escape(node.dataset.errorFor)}"]`);
      if (input && theme.invalid) input.classList.toggle(theme.invalid, !!message);
    });
    const first = host.querySelector('[data-error-for]:not(:empty)');
    if (first) first.parentElement.scrollIntoView({ block: 'center', behavior: 'smooth' });
  }

  // ---- Signature -----------------------------------------------------------
  // Records the pen path only. Cropping, scaling and the stored image are made by
  // the API (SignatureRenderer) from these strokes.
  function signaturePad(canvas, onStart) {
    const ctx = canvas.getContext('2d');
    let strokes = [];
    let current = null;

    function clear() {
      ctx.fillStyle = '#fff';
      ctx.fillRect(0, 0, canvas.width, canvas.height);
      ctx.strokeStyle = '#111';
      ctx.lineWidth = 5;
      ctx.lineCap = 'round';
      ctx.lineJoin = 'round';
      strokes = [];
      current = null;
    }

    function point(e) {
      const r = canvas.getBoundingClientRect();
      return [(e.clientX - r.left) * (canvas.width / r.width), (e.clientY - r.top) * (canvas.height / r.height)];
    }

    canvas.addEventListener('pointerdown', e => {
      e.preventDefault();
      if (onStart) onStart();
      const [x, y] = point(e);
      current = [x, y];
      strokes.push(current);
      ctx.beginPath();
      ctx.moveTo(x, y);
    });
    canvas.addEventListener('pointermove', e => {
      if (!current) return;
      e.preventDefault();
      const [x, y] = point(e);
      current.push(x, y);
      ctx.lineTo(x, y);
      ctx.stroke();
    });
    ['pointerup', 'pointerleave', 'pointercancel'].forEach(ev => canvas.addEventListener(ev, () => { current = null; }));

    clear();
    return {
      clear,
      payload: () => ({
        width: canvas.width,
        height: canvas.height,
        strokes: strokes.map(s => s.map(n => Math.round(n * 10) / 10))
      })
    };
  }

  // ---- Consent screen ------------------------------------------------------
  // els: { root, title, guestName, languageLabel?, language, terms, accepted,
  //        acceptText, signatureTitle, canvas, clearBtn, submitBtn, message }
  // Every text comes from consent.views[language], built by the API.
  function consentScreen(els, options) {
    let consent = null;
    const pad = signaturePad(els.canvas, () => { els.accepted.checked = true; });

    function view() {
      return consent && consent.views ? consent.views[els.language.value] || consent.views.en : null;
    }

    function render() {
      const v = view();
      if (!v) return;
      els.root.setAttribute('dir', v.dir);
      document.documentElement.lang = v.language;
      els.title.textContent = v.title;
      els.guestName.textContent = v.guestLine;
      if (els.languageLabel) els.languageLabel.textContent = v.languageLabel;
      els.terms.textContent = v.terms;
      els.acceptText.textContent = v.acceptText;
      els.signatureTitle.textContent = v.signatureTitle;
      els.clearBtn.textContent = v.clearText;
      els.submitBtn.textContent = v.submitText;
    }

    function setMessage(text, isError) {
      els.message.textContent = text || '';
      els.message.classList.toggle('isError', !!isError);
    }

    els.language.addEventListener('change', render);
    els.clearBtn.addEventListener('click', () => pad.clear());
    els.submitBtn.addEventListener('click', async () => {
      if (!consent) return;
      const id = consent.id;
      els.submitBtn.disabled = true;
      setMessage(view().savingText);
      const r = await api(`/api/consents/${encodeURIComponent(id)}/sign`, {
        json: { accepted: els.accepted.checked, language: els.language.value, signature: pad.payload() }
      });
      els.submitBtn.disabled = false;
      if (!consent || consent.id !== id) return;
      if (r.ok) {
        setMessage(r.data && r.data.message);
        if (options && options.onSigned) options.onSigned();
      } else {
        setMessage(r.error, true);
      }
    });

    return {
      get id() { return consent ? consent.id : null; },
      show(next) {
        const isNew = !consent || consent.id !== next.id;
        consent = next;
        if (isNew) {
          els.language.value = next.language === 'ar' ? 'ar' : 'en';
          els.accepted.checked = false;
          pad.clear();
          setMessage('');
        }
        render();
      },
      reset() {
        consent = null;
        els.accepted.checked = false;
        pad.clear();
        setMessage('');
      }
    };
  }

  window.GuestGate = { api, renderForm, collectForm, showFormErrors, signaturePad, consentScreen };
})();

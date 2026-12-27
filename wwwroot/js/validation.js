// Browser-side helpers. The server re-checks everything, this just gives instant feedback.
document.addEventListener('DOMContentLoaded', function () {
  // Phone fields: only digits can be typed or pasted, max 11
  document.querySelectorAll('input[data-phone]').forEach(function (el) {
    el.addEventListener('input', function () {
      var cleaned = el.value.replace(/\D/g, '').slice(0, 11);
      if (el.value !== cleaned) el.value = cleaned;
      el.setCustomValidity(/^03[0-9]{9}$/.test(cleaned) || cleaned === ''
        ? '' : 'Enter exactly 11 digits starting with 03, e.g. 03001234567');
    });
    el.dispatchEvent(new Event('input'));
  });

  // Password rules checklist (turns green as each rule is met) - one per form
  document.querySelectorAll('input[data-pw-rules]').forEach(function (pw) {
    var form = pw.closest('form');
    var items = form.querySelectorAll('[data-rule]');
    var tests = {
      len: function (p) { return p.length >= 8 && p.length <= 64; },
      upper: function (p) { return /[A-Z]/.test(p); },
      lower: function (p) { return /[a-z]/.test(p); },
      digit: function (p) { return /[0-9]/.test(p); },
      special: function (p) { return /[^A-Za-z0-9\s]/.test(p); },
      space: function (p) { return !/\s/.test(p); }
    };
    function check() {
      var all = true;
      items.forEach(function (li) {
        var ok = tests[li.dataset.rule](pw.value);
        all = all && ok;
        li.classList.toggle('text-green-700', ok);
        li.classList.toggle('text-outline', !ok);
        li.querySelector('.rule-icon').textContent = ok ? 'check_circle' : 'radio_button_unchecked';
      });
      pw.setCustomValidity(all ? '' : 'Password does not meet all the rules below.');
    }
    pw.addEventListener('input', check);
    check();

    var confirm = form.querySelector('input[data-confirm]');
    if (confirm) {
      var match = function () { confirm.setCustomValidity(confirm.value === pw.value ? '' : 'Passwords do not match.'); };
      confirm.addEventListener('input', match);
      pw.addEventListener('input', match);
    }
  });
});

// ---- more input rules: names, emails, free text, card fields, time ranges ----
document.addEventListener('DOMContentLoaded', function () {
  function on(sel, fn) { document.querySelectorAll(sel).forEach(fn); }

  // Names: letters, spaces . ' - only (no digits or symbols)
  on('input[data-name]', function (el) {
    el.addEventListener('input', function () {
      var cleaned = el.value.replace(/[^\p{L} .'\-]/gu, '').replace(/^[^\p{L}]+/u, '');
      if (el.value !== cleaned) el.value = cleaned;
      el.setCustomValidity(cleaned === '' || /^\p{L}[\p{L} .'\-]{1,59}$/u.test(cleaned)
        ? '' : 'Name must be 2 to 60 letters. Digits and symbols are not allowed.');
    });
    el.dispatchEvent(new Event('input'));
  });

  // Email: must contain @ and a real domain such as .com
  var emailRx = /^[A-Za-z0-9]+([._%+\-][A-Za-z0-9]+)*@([A-Za-z0-9]+(-[A-Za-z0-9]+)*\.)+[A-Za-z]{2,}$/;
  on('input[data-email]', function (el) {
    function chk() {
      var v = el.value.trim();
      el.setCustomValidity(v === '' || emailRx.test(v) ? '' : 'Enter a valid email with @ and a domain, e.g. name@example.com');
    }
    el.addEventListener('input', chk);
    chk();
  });

  // Free text (title, qualifications, expertise): letters, numbers, spaces and , . ( ) & ' / -
  on('input[data-text]', function (el) {
    el.addEventListener('input', function () {
      var cleaned = el.value.replace(/[^\p{L}0-9 ,.()&'\/\-]/gu, '');
      if (el.value !== cleaned) el.value = cleaned;
    });
  });

  // Digits only (CVV)
  on('input[data-digits]', function (el) {
    el.addEventListener('input', function () {
      var c = el.value.replace(/[^0-9]/g, '');
      if (el.value !== c) el.value = c;
    });
  });

  // Card number: digits only, grouped in 4s, must pass the Luhn check
  function luhn(d) {
    var sum = 0, alt = false;
    for (var i = d.length - 1; i >= 0; i--) {
      var n = +d[i];
      if (alt) { n *= 2; if (n > 9) n -= 9; }
      sum += n; alt = !alt;
    }
    return sum % 10 === 0;
  }
  on('input[data-card]', function (el) {
    el.addEventListener('input', function () {
      var d = el.value.replace(/[^0-9]/g, '').slice(0, 19);
      el.value = d.replace(/(.{4})/g, '$1 ').trim();
      el.setCustomValidity(d === '' || (d.length >= 13 && luhn(d)) ? '' : 'Enter a valid card number.');
    });
  });

  // Card expiry: MM/YY, month 01-12, not expired
  on('input[data-expiry]', function (el) {
    el.addEventListener('input', function () {
      var d = el.value.replace(/[^0-9]/g, '').slice(0, 4);
      el.value = d.length > 2 ? d.slice(0, 2) + '/' + d.slice(2) : d;
      var ok = true;
      if (el.value.length === 5) {
        var m = +d.slice(0, 2), y = 2000 + +d.slice(2);
        ok = m >= 1 && m <= 12 && new Date(y, m, 1) > new Date();
      }
      el.setCustomValidity(el.value === '' || ok ? '' : 'Enter a valid, unexpired date as MM/YY.');
    });
  });

  // Slot form: end time must be after start time
  on('form[data-time-range]', function (f) {
    var s = f.querySelector('[data-time-start]'), e = f.querySelector('[data-time-end]');
    function chk() { e.setCustomValidity(s.value && e.value && e.value <= s.value ? 'End time must be after the start time.' : ''); }
    s.addEventListener('input', chk);
    e.addEventListener('input', chk);
    chk();
  });
});

// ---- doctor registration, payment and admin forms ----
document.addEventListener('DOMContentLoaded', function () {
  function on(sel, fn) { document.querySelectorAll(sel).forEach(fn); }

  // PMDC number: 3-6 digits, a dash and one letter (12345-P). Upper-cased automatically.
  on('input[data-pmdc]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.toUpperCase().replace(/[^0-9A-Z\-]/g, '');
      if (el.value !== v) el.value = v;
      el.setCustomValidity(v === '' || /^[0-9]{3,6}-[A-Z]$/.test(v) ? '' : 'Use the format 12345-P (3 to 6 digits, a dash, one letter).');
    });
    el.dispatchEvent(new Event('input'));
  });

  // CNIC: exactly 13 digits, first digit 1-7
  on('input[data-cnic]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.replace(/[^0-9]/g, '').slice(0, 13);
      if (el.value !== v) el.value = v;
      el.setCustomValidity(v === '' || /^[1-7][0-9]{12}$/.test(v) ? '' : 'CNIC must be 13 digits, e.g. 3520212345671.');
    });
    el.dispatchEvent(new Event('input'));
  });

  // Transaction ID: letters and numbers only, upper-cased
  on('input[data-tid]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.toUpperCase().replace(/[^0-9A-Z]/g, '').slice(0, 20);
      if (el.value !== v) el.value = v;
      el.setCustomValidity(v === '' || v.length >= 6 ? '' : 'Transaction ID must be 6 to 20 letters or numbers.');
    });
  });

  // Reference (admin payouts / refunds): letters, numbers, dashes
  on('input[data-ref]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.toUpperCase().replace(/[^0-9A-Z\-]/g, '').slice(0, 30);
      if (el.value !== v) el.value = v;
      el.setCustomValidity(v === '' || v.length >= 6 ? '' : 'Reference must be 6 to 30 letters, numbers or dashes.');
    });
  });

  // IBAN (24 chars) with mod-97 check digits, or an 11-digit mobile number, depending on the selected method
  function ibanOk(v) {
    if (!/^PK[0-9]{2}[A-Z0-9]{4}[0-9]{16}$/.test(v)) return false;
    var s = v.slice(4) + v.slice(0, 4), rem = 0;
    for (var i = 0; i < s.length; i++) {
      var c = s.charAt(i), n = /[0-9]/.test(c) ? +c : c.charCodeAt(0) - 55;
      rem = n < 10 ? (rem * 10 + n) % 97 : (rem * 100 + n) % 97;
    }
    return rem === 1;
  }
  on('select[data-account-method]', function (sel) {
    var input = document.getElementById(sel.dataset.accountMethod);
    var iban = sel.dataset.accountIban === 'true';
    var bankBox = sel.dataset.bankBox ? document.getElementById(sel.dataset.bankBox) : null;
    function apply() {
      var bank = sel.value === 'Bank';
      if (bankBox) {
        bankBox.hidden = !bank;
        var bs = bankBox.querySelector('select');
        if (bs) bs.required = bank;
      }
      input.placeholder = bank ? (iban ? 'PK56MEZN0001234567890123' : 'Account number') : '03001234567';
      input.maxLength = bank ? 24 : 11;
      check();
    }
    function check() {
      var bank = sel.value === 'Bank';
      var v = input.value.replace(/\s/g, '').toUpperCase();
      if (bank) {
        input.value = v.replace(/[^0-9A-Z]/g, '').slice(0, 24);
        v = input.value;
        var ok = iban ? ibanOk(v) : /^[0-9A-Z]{8,24}$/.test(v);
        input.setCustomValidity(v === '' || ok ? '' : (iban ? 'Enter a valid 24-character IBAN (check digits must match).' : 'Account number must be 8 to 24 letters or numbers.'));
      } else {
        input.value = v.replace(/[^0-9]/g, '').slice(0, 11);
        v = input.value;
        input.setCustomValidity(v === '' || /^03[0-9]{9}$/.test(v) ? '' : 'Enter exactly 11 digits starting with 03.');
      }
    }
    sel.addEventListener('change', apply);
    input.addEventListener('input', check);
    apply();
  });

  // Upload: check type and size before sending
  on('input[data-file]', function (el) {
    el.addEventListener('change', function () {
      var f = el.files && el.files[0];
      var msg = '';
      if (f) {
        if (!/\.(pdf|jpe?g|png)$/i.test(f.name)) msg = 'Only PDF, JPG or PNG files are allowed.';
        else if (f.size > 2 * 1024 * 1024) msg = 'The file is too large. Maximum size is 2 MB.';
      }
      el.setCustomValidity(msg);
      if (msg) el.reportValidity();
    });
  });

  // Registration tabs: patient / doctor
  var tabs = document.querySelectorAll('.type-tab');
  tabs.forEach(function (btn) {
    btn.addEventListener('click', function () {
      tabs.forEach(function (b) {
        var active = b === btn;
        b.classList.toggle('border-primary', active);
        b.classList.toggle('bg-secondary-container', active);
        b.classList.toggle('border-outline-variant', !active);
      });
      ['Patient', 'Doctor'].forEach(function (t) { document.getElementById('tab-' + t).hidden = (t !== btn.dataset.tab); });
      document.querySelectorAll('[data-panel]').forEach(function (p) { p.hidden = (p.dataset.panel !== btn.dataset.tab); });
      window.scrollTo({ top: 0, behavior: 'smooth' });
    });
  });

  // "My hospital is not listed" shows the new-hospital fields
  on('select[data-hospital-select]', function (sel) {
    var box = document.getElementById('new-hospital');
    var inputs = box.querySelectorAll('input[type=text], input:not([type])');
    function apply() {
      var other = sel.value === '0';
      box.hidden = !other;
      ['d-NewHospitalName', 'd-NewHospitalAddress'].forEach(function (id) {
        document.getElementById(id).required = other;
      });
    }
    sel.addEventListener('change', apply);
    apply();
  });

  // Payment page: wallet (JazzCash / Easypaisa) fields or card fields, depending on the chosen method
  on('[data-pay-method]', function (radio) {
    radio.addEventListener('change', function () {
      var card = radio.dataset.kind === 'card';
      var wallet = document.getElementById('wallet-fields');
      var cardBox = document.getElementById('card-fields');
      if (wallet) { wallet.hidden = card; wallet.querySelectorAll('input').forEach(function (i) { i.required = !card; }); }
      if (cardBox) { cardBox.hidden = !card; cardBox.querySelectorAll('input').forEach(function (i) { i.required = card; }); }
      var note = document.getElementById('pay-note');
      var label = document.getElementById('acct-label');
      if (label && !card) label.textContent = radio.value + ' mobile number';
      if (note) {
        note.innerHTML = card
          ? 'Your card is charged right away and your appointment is confirmed immediately. No app approval is needed.'
          : 'After you confirm, a payment request is sent to your <span id="app-name">' + radio.value + ' app</span>. Approve it there and your appointment is confirmed.';
      }
    });
  });

  // digits only (CNIC last 6, CVV)
  on('input[data-digits]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.replace(/[^0-9]/g, '');
      if (el.value !== v) el.value = v;
      var min = +(el.getAttribute('minlength') || 0);
      el.setCustomValidity(v === '' || v.length >= (min || 3) ? '' : 'Too short.');
    });
  });

  // card number: groups of 4, Luhn check
  function luhn(num) {
    var sum = 0, dbl = false;
    for (var i = num.length - 1; i >= 0; i--) {
      var d = +num.charAt(i);
      if (dbl) { d *= 2; if (d > 9) d -= 9; }
      sum += d; dbl = !dbl;
    }
    return sum % 10 === 0;
  }
  on('input[data-card-number]', function (el) {
    el.addEventListener('input', function () {
      var digits = el.value.replace(/[^0-9]/g, '').slice(0, 19);
      el.value = digits.replace(/(.{4})/g, '$1 ').trim();
      el.setCustomValidity(digits === '' || (digits.length >= 13 && luhn(digits)) ? '' : 'This card number does not look right.');
    });
  });
  // expiry: MM/YY, must be a real month that has not passed
  on('input[data-card-expiry]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.replace(/[^0-9]/g, '').slice(0, 4);
      if (v.length >= 3) v = v.slice(0, 2) + '/' + v.slice(2);
      el.value = v;
      var ok = true;
      if (v.length === 5) {
        var mm = +v.slice(0, 2), yy = 2000 + +v.slice(3);
        var now = new Date();
        ok = mm >= 1 && mm <= 12 && (yy > now.getFullYear() || (yy === now.getFullYear() && mm >= now.getMonth() + 1));
      }
      el.setCustomValidity(v === '' || (v.length === 5 && ok) ? '' : 'Enter a valid expiry date (MM/YY) that has not passed.');
    });
  });
  on('input[data-sender-account]', function (el) {
    el.addEventListener('input', function () {
      var v = el.value.replace(/[^0-9]/g, '').slice(0, 11);
      if (el.value !== v) el.value = v;
      el.setCustomValidity(v === '' || /^03[0-9]{9}$/.test(v) ? '' : 'Enter exactly 11 digits starting with 03.');
    });
    el.dispatchEvent(new Event('input'));
  });

  // Reservation countdown on the payment page
  on('[data-countdown]', function (el) {
    var left = +el.dataset.countdown;
    function tick() {
      if (left <= 0) { el.textContent = 'expired'; location.reload(); return; }
      var m = Math.floor(left / 60), s = left % 60;
      el.textContent = m + ':' + (s < 10 ? '0' : '') + s;
      left--; setTimeout(tick, 1000);
    }
    tick();
  });

  // Copy-to-clipboard buttons
  on('[data-copy]', function (b) {
    b.addEventListener('click', function () {
      if (navigator.clipboard) navigator.clipboard.writeText(b.dataset.copy);
      var t = b.textContent; b.textContent = 'Copied'; setTimeout(function () { b.textContent = t; }, 1200);
    });
  });
});

// ---- email code page ----
document.addEventListener('DOMContentLoaded', function () {
  document.querySelectorAll('input[data-otp]').forEach(function (el) {
    el.addEventListener('input', function () {
      var v = el.value.replace(/[^0-9]/g, '').slice(0, 6);
      if (el.value !== v) el.value = v;
    });
  });
  document.querySelectorAll('[data-resend]').forEach(function (b) {
    var left = +b.dataset.resend;
    if (left <= 0) return;
    var label = b.textContent;
    (function tick() {
      if (left <= 0) { b.disabled = false; b.textContent = label; return; }
      b.textContent = label + ' (' + left + 's)';
      left--; setTimeout(tick, 1000);
    })();
  });
});

// ---- weekly schedule grid ----
document.addEventListener('DOMContentLoaded', function () {
  document.querySelectorAll('[data-schedule-grid]').forEach(function (grid) {
    var rows = grid.querySelectorAll('[data-row]');   // 2 per day: Mon, Mon, Tue, Tue ...
    var copy = grid.querySelector('[data-copy-mon]');
    if (copy) copy.addEventListener('click', function () {
      for (var r = 2; r < 10; r++) {
        var from = rows[r % 2], to = rows[r];
        var a = from.querySelectorAll('input[type=time]'), b = to.querySelectorAll('input[type=time]');
        b[0].value = a[0].value; b[1].value = a[1].value;
      }
    });
    var clear = grid.querySelector('[data-clear-grid]');
    if (clear) clear.addEventListener('click', function () {
      grid.querySelectorAll('input[type=time]').forEach(function (i) { i.value = ''; });
    });
  });
});

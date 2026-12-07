// ============================================================
//  KBrowser — клавиатурная навигация по веб-страницам
//  Инжектируется во каждую страницу через
//  CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync
//
//  Клавиши:
//    W / S / A / D — плавная прокрутка страницы
//    ПРОБЕЛ        — прокрутка на один экран вниз
//    E / Q         — переход к следующей / предыдущей ссылке
//    ENTER         — открыть выделенную ссылку
//    ESC           — сбросить выделение
// ============================================================
(function () {
    if (window.__kbrowserInit) return;
    window.__kbrowserInit = true;

    // Флаг включённости навигации; C# обновляет его при загрузке документа
    window.__kbEnabled = true;

    var SCROLL_STEP = 80;      // пикселей за нажатие W/A/S/D
    var activeLink = null;     //currently выделенная ссылка

    // Проверяем, не находится ли фокус в поле ввода —
    // тогда клавиши должны печатать символы, а не навигировать
    function isTypingTarget() {
        var a = document.activeElement;
        if (!a) return false;
        var tag = a.tagName;
        return tag === 'INPUT' || tag === 'TEXTAREA' ||
               tag === 'SELECT' || a.isContentEditable === true;
    }

    // Сбор ссылок в порядке их появления в DOM (сверху вниз, слева направо).
    // querySelectorAll гарантирует документный порядок обхода.
    function visibleLinks() {
        var nodes = document.querySelectorAll(
            'a[href], area[href], button, [role="link"], [role="button"], ' +
            '[tabindex]:not([tabindex="-1"]), [onclick], input[type="submit"]'
        );
        var list = [];
        for (var i = 0; i < nodes.length; i++) {
            var el = nodes[i];
            var r = el.getBoundingClientRect();
            if (r.width === 0 && r.height === 0) continue;      // скрыт
            var st = window.getComputedStyle(el);
            if (st.display === 'none' || st.visibility === 'hidden') continue;
            list.push(el);
        }
        return list;
    }

    function clearActive() {
        if (activeLink) {
            activeLink.style.outline = '';
            activeLink.style.outlineOffset = '';
            activeLink.style.boxShadow = '';
            activeLink.style.borderRadius = '';
        }
        activeLink = null;
    }

    // Визуальная индикация активной ссылки: рамка + подсветка + прокрутка к ней
    function highlight(el) {
        clearActive();
        activeLink = el;
        el.style.outline = '3px solid #ff5722';
        el.style.outlineOffset = '2px';
        el.style.boxShadow = '0 0 0 6px rgba(255, 87, 34, 0.25)';
        el.style.borderRadius = '4px';
        try {
            el.scrollIntoView({ block: 'center', behavior: 'smooth' });
        } catch (e) { /* старые браузеры */ }
    }

    // Переход к следующей (dir=1) или предыдущей (dir=-1) ссылке.
    // При достижении конца списка — возврат к первой (циклический обход).
    function move(dir) {
        var links = visibleLinks();
        if (links.length === 0) return;
        var i = links.indexOf(activeLink);
        if (i === -1) i = (dir > 0) ? -1 : 0;
        i = (i + dir + links.length) % links.length;
        highlight(links[i]);
    }

    document.addEventListener('keydown', function (e) {
        if (!window.__kbEnabled) return;
        // Не мешаем системным сочетаниям (Ctrl+C и т.п.)
        if (e.ctrlKey || e.altKey || e.metaKey) return;
        // В полях ввода клавиши работают как обычно
        if (isTypingTarget()) return;

        var key = (e.key && e.key.length === 1) ? e.key.toLowerCase() : e.key;

        if (key === 'w') {
            e.preventDefault();
            window.scrollBy({ top: -SCROLL_STEP, behavior: 'smooth' });
        } else if (key === 's') {
            e.preventDefault();
            window.scrollBy({ top: SCROLL_STEP, behavior: 'smooth' });
        } else if (key === 'a') {
            e.preventDefault();
            window.scrollBy({ left: -SCROLL_STEP, behavior: 'smooth' });
        } else if (key === 'd') {
            e.preventDefault();
            window.scrollBy({ left: SCROLL_STEP, behavior: 'smooth' });
        } else if (e.key === ' ' || e.code === 'Space') {
            // ПРОБЕЛ = Page Down; поданяем стандартную прокрутку страницы
            e.preventDefault();
            window.scrollBy({ top: window.innerHeight * 0.9, behavior: 'smooth' });
        } else if (key === 'e') {
            e.preventDefault();
            move(1);
        } else if (key === 'q') {
            e.preventDefault();
            move(-1);
        } else if (e.key === 'Enter') {
            if (activeLink) {
                e.preventDefault();
                activeLink.click();   // открывает ссылку в текущей вкладке
            }
        } else if (e.key === 'Escape') {
            clearActive();            // сброс выделения
        }
    }, true); // capture-фаза — обрабатываем раньше самой страницы

    // Клик мышью снимает выделение
    document.addEventListener('click', function () { clearActive(); }, true);

    // ============================================================
    //  Горячие клавиши приложения — сообщаются host-приложению
    //  через window.chrome.webview.postMessage (аналог
    //  CoreWebView2Controller.AcceleratorKeyPressed)
    // ============================================================
    document.addEventListener('keydown', function (e) {
        var combo = null;

        if (e.altKey && !e.ctrlKey) {
            if (e.key === 'ArrowLeft') combo = 'back';
            else if (e.key === 'ArrowRight') combo = 'forward';
        } else if (e.ctrlKey && !e.altKey) {
            var k = (e.key || '').toLowerCase();
            if (k === 't') combo = 'newtab';
            else if (k === 'w') combo = 'closetab';
            else if (k === 'l') combo = 'address';
            else if (k === 'f') combo = 'find';
            else if (k === 'r') combo = 'reload';
            else if (e.key === '=' || e.key === '+') combo = 'zoomin';
            else if (e.key === '-') combo = 'zoomout';
            else if (k === '0') combo = 'zoomreset';
        } else if (e.key === 'F5') {
            combo = 'reload';
        }

        if (combo) {
            e.preventDefault();
            e.stopPropagation();
            try { window.chrome.webview.postMessage({ cmd: combo }); } catch (err) { }
        }
    }, true);
})();
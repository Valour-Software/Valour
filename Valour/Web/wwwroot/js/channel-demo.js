const demo = document.querySelector('.chat-sample');
const panes = [...demo.querySelectorAll('.channel')];
const picker = demo.querySelector('.demo-picker');
const divider = demo.querySelector('.demo-divider');
const mobile = matchMedia('(max-width: 820px)');

function showPane(index, single) {
    demo.classList.toggle('single', single);
    panes.forEach((pane, i) => {
        pane.hidden = single && i !== index;
        pane.querySelector('.close-pane').hidden = single;
        pane.querySelector('.restore-pane').hidden = !single;
        picker.children[i].setAttribute('aria-pressed', String(i === index));
    });
    picker.hidden = !mobile.matches;
    divider.hidden = single;
}

function resize(percent) {
    const minimum = Math.ceil(300 / demo.clientWidth * 100);
    const split = Math.max(minimum, Math.min(100 - minimum, Math.round(percent)));
    demo.style.setProperty('--split', split + '%');
    divider.setAttribute('aria-valuemin', minimum);
    divider.setAttribute('aria-valuemax', 100 - minimum);
    divider.setAttribute('aria-valuenow', split);
}

new ResizeObserver(() => {
    if (!mobile.matches) resize(Number(divider.getAttribute('aria-valuenow')));
}).observe(demo);
divider.onpointerdown = event => divider.setPointerCapture(event.pointerId);
divider.onpointermove = event => {
    if (!divider.hasPointerCapture(event.pointerId)) return;
    resize((event.clientX - demo.getBoundingClientRect().left) / demo.clientWidth * 100);
};
divider.onkeydown = event => {
    const split = Number(divider.getAttribute('aria-valuenow'));
    const positions = { ArrowLeft: split - 2, ArrowRight: split + 2, Home: 0, End: 100 };
    if (!Object.hasOwn(positions, event.key)) return;
    event.preventDefault();
    resize(positions[event.key]);
};

function setupChannel(pane, index) {
    const find = selector => pane.querySelector(selector);
    const log = find('.demo-messages');
    const empty = find('.no-results');
    const search = find('input[type=search]');
    const toggle = find('.toggle-search');
    const members = find('.demo-members');
    const people = find('.toggle-members');
    const form = find('form');
    const input = find('input[type=text]');
    const emoji = find('.demo-emoji');

    picker.children[index].onclick = () => showPane(index, true);
    find('.close-pane').onclick = () => {
        showPane(1 - index, true);
        panes[1 - index].querySelector('.restore-pane').focus();
    };
    find('.restore-pane').onclick = () => {
        showPane(index, false);
        find('.close-pane').focus();
    };

    function filter() {
        const term = search.value.trim().toLowerCase();
        empty.hidden = false;
        for (const row of log.querySelectorAll('.chat-line')) {
            row.hidden = !row.textContent.toLowerCase().includes(term);
            if (!row.hidden) empty.hidden = true;
        }
    }

    toggle.onclick = () => {
        search.hidden = !search.hidden;
        find('.demo-topic span').hidden = !search.hidden;
        toggle.setAttribute('aria-expanded', String(!search.hidden));
        search.value = '';
        filter();
        (search.hidden ? toggle : search).focus();
    };
    search.oninput = filter;
    search.onkeydown = event => {
        if (event.key === 'Escape') toggle.click();
    };
    people.onclick = () => {
        members.hidden = !members.hidden;
        people.setAttribute('aria-expanded', String(!members.hidden));
    };

    if (emoji.hidePopover) {
        emoji.onclick = event => {
            const icon = event.target.closest('button')?.textContent;
            if (!icon) return;
            if (input.value.length - (input.selectionEnd - input.selectionStart) + icon.length <= input.maxLength)
                input.setRangeText(icon, input.selectionStart, input.selectionEnd, 'end');
            emoji.hidePopover();
            input.focus();
        };
    } else {
        emoji.hidden = find('[popovertarget]').hidden = true;
    }

    form.onsubmit = event => {
        event.preventDefault();
        const message = input.value.trim();
        if (!message) return;
        if (!search.hidden) toggle.click();
        const row = find('.chat-line').cloneNode(true);
        row.querySelector('img').src = '/media/avatars/icon-5.webp';
        row.querySelector('strong').textContent = 'You';
        row.querySelector('time').textContent = '(' + new Date().toLocaleTimeString([], {timeStyle: 'short'}) + ')';
        row.querySelector('p').textContent = message;
        empty.before(row);
        log.scrollTop = log.scrollHeight;
        input.value = '';
        input.focus();
    };
    form.hidden = toggle.hidden = people.hidden = false;
}

panes.forEach(setupChannel);
mobile.onchange = () => showPane(panes.findIndex(pane => !pane.hidden), mobile.matches);
showPane(0, mobile.matches);
document.querySelector('#demo-note').hidden = false;

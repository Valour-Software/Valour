const voyage = document.querySelector('.voyage');
const passage = document.querySelector('.passage');
const path = passage.querySelector('path');
const rocket = passage.querySelector('.rocket');
const length = path.getTotalLength();
const square = document.querySelector('.square');
const walk = square.querySelector('input');
const neighbors = [...square.querySelectorAll('.neighbor')];
let exploring = false;
let walked = false;

function move() {
    const x = Math.max(9, Math.min(91, walk.valueAsNumber));
    square.style.setProperty('--position', x + '%');
    for (const neighbor of neighbors) {
        const distance = Math.abs(x - neighbor.offsetLeft / square.clientWidth * 100);
        neighbor.style.setProperty('--volume', Math.min(1, Math.max(0, (35 - distance) / 19)));
    }
    walk.setAttribute('aria-valuetext', x < 44 ? 'Near Kai' : x > 56 ? 'Near Mira' : 'By the fountain');
}

walk.hidden = false;
document.querySelector('#walk-hint').hidden = false;
// The short demonstration yields immediately to touch, mouse or keyboard.
for (const event of ['focus', 'pointerdown', 'input']) {
    walk.addEventListener(event, () => { exploring = true; });
}
walk.addEventListener('input', move);
new ResizeObserver(move).observe(square);
move();

function crossSquare() {
    const start = performance.now();
    function step(now) {
        if (exploring || voyage.classList.contains('paused')) return;
        const t = Math.min(1, Math.max(0, (now - start - 750) / 2400));
        const next = Math.round(31 + 38 * t * t * (3 - 2 * t));
        if (walk.valueAsNumber !== next) {
            walk.valueAsNumber = next;
            move();
        }
        if (t < 1) requestAnimationFrame(step);
    }
    requestAnimationFrame(step);
}

// Follow the drawn route only while it is in view. Scrolling backwards
// retraces the flight without taking control of scrolling.
function fly() {
    const rect = passage.getBoundingClientRect();
    const progress = Math.max(0, Math.min(1, (innerHeight - rect.top) / (innerHeight + rect.height)));
    const point = path.getPointAtLength(length * (.16 + .66 * progress));
    rocket.style.left = point.x / 6 + '%';
    rocket.style.top = point.y / 3.8 + '%';
}

let inView = false;
function syncFlight() {
    if (inView && !voyage.classList.contains('paused')) {
        fly();
        window.addEventListener('scroll', fly, { passive: true });
        window.addEventListener('resize', fly);
    } else {
        window.removeEventListener('scroll', fly);
        window.removeEventListener('resize', fly);
    }
}
new MutationObserver(syncFlight).observe(voyage, { attributes: true, attributeFilter: ['class'] });
const observer = new IntersectionObserver(entries => {
    for (const entry of entries) {
        if (entry.target === passage) {
            inView = entry.isIntersecting;
            syncFlight();
        } else if (entry.target === square) {
            if (entry.intersectionRatio >= .55 && !walked) {
                walked = true;
                crossSquare();
                observer.unobserve(square);
            }
        } else if (entry.isIntersecting) {
            entry.target.classList.add('playing');
            observer.unobserve(entry.target);
        }
    }
}, { threshold: [.18, .55] });
for (const scene of document.querySelectorAll('.network, .chat-sample, .passage, .square')) observer.observe(scene);

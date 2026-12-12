import { createHorizon } from './horizon.js';

const voyage = document.querySelector('.voyage');
const space = voyage.querySelector('.space');
const nebula = space.querySelector('.nebula');
const stars = space.querySelector('.stars');
const globe = space.querySelector('.globe');
const destination = voyage.querySelector('.world-view');
const motion = voyage.querySelector('[data-motion]');
const walker = voyage.querySelector('.spacewalk');
const flight = voyage.querySelector('.flight');
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const ctx = stars.getContext('2d');
let planet = createHorizon(globe);
voyage.classList.add('enhanced');
voyage.classList.toggle('fallback', !planet);
let paused = reduced.matches;
let visible = true;
let previousScroll, frame, last = 0, time = 0, width, height, scale, end;
let pointerX = 0, pointerY = 0, eyeX = 0, eyeY = 0;

const dust = Array.from({ length: 720 }, () => ({
    x: Math.random() - .5, y: Math.random() - .5,
    depth: .15 + Math.random() * .85, phase: Math.random() * 6.28
}));

const mix = (a, b, t) => a + (b - a) * t;
const clamp = value => Math.min(1, Math.max(0, value));
const smooth = t => t * t * (3 - 2 * t);

function measure() {
    width = space.clientWidth;
    height = space.clientHeight;
    const ratio = Math.min(devicePixelRatio, 2, Math.sqrt(3200000 / (width * height)));
    stars.width = width * ratio;
    stars.height = height * ratio;
    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
    scale = Math.min(ratio, Math.sqrt(1800000 / (width * height)));
    globe.width = width * scale;
    globe.height = height * scale;
    const rect = destination.getBoundingClientRect();
    const area = voyage.getBoundingClientRect();
    end = {
        x: rect.left + rect.width / 2,
        y: rect.top + rect.height / 2 - area.bottom + height,
        radius: rect.height * .37,
        distance: area.height - height,
        startX: walker.parentElement.getBoundingClientRect().left + walker.offsetLeft + walker.offsetWidth / 2,
        startY: walker.parentElement.getBoundingClientRect().top - area.top + walker.offsetTop + walker.offsetHeight / 2
    };
    requestDraw();
}

// Project a field of stars towards the viewer. The first second follows the
// flight home on the app loading screen, then the trails settle to points.
function drawStars(progress, launch) {
    ctx.clearRect(0, 0, width, height);
    ctx.lineCap = 'round';
    ctx.strokeStyle = '#deefff';
    const count = Math.min(dust.length, Math.round(width * height / 1800));
    for (let i = 0; i < count; i++) {
        const star = dust[i];
        const z = star.depth;
        const zoom = (1.15 + z * progress * .6) * (1 - launch * z * .68);
        const dx = width * star.x * zoom, dy = height * star.y * zoom;
        const x = width / 2 + dx + z * eyeX * 50;
        const y = height / 2 + dy + z * eyeY * 38;
        ctx.globalAlpha = (.57 + .32 * Math.sin(time * z + star.phase)) * z;
        ctx.lineWidth = .55 + z * 1.45;
        ctx.beginPath();
        ctx.moveTo(x, y);
        ctx.lineTo(x - dx * launch * .32, y - dy * launch * .32 + .1);
        ctx.stroke();
    }
    ctx.globalAlpha = 1;
}

// Canis Victor, traced from the same logo coordinates as the sign-in sky.
const constellation = [[292,72],[190,130],[129,273],[170,352],[256,367],[292,178],
    [401,160],[446,178],[424,262],[305,352],[211,200],[328,245],[140,412],[201,427],[268,433]];
function drawVictor(progress) {
    if (width <= 820 || progress === 1) return;
    ctx.save();
    const unit = Math.min(width / 3100, height / 1950);
    ctx.translate(width * .139 + eyeX * 24, height * .41 + eyeY * 24);
    ctx.rotate(-.24);
    ctx.scale(unit, unit);
    ctx.translate(-280, -250);
    ctx.strokeStyle = '#bbddff';
    ctx.fillStyle = '#ffffff';
    ctx.lineWidth = 1 / unit;
    ctx.globalAlpha = (1 - progress) * .24;
    for (const path of [[0,1,2,3,4,9,8,7,6,5,0],[12,13,14],[4,13]]) {
        ctx.beginPath();
        for (const i of path) ctx.lineTo(...constellation[i]);
        ctx.stroke();
    }
    for (const [x,y] of constellation) {
        ctx.globalAlpha = (1 - progress) * (.75 + .22 * Math.sin(time + x));
        ctx.beginPath();
        ctx.arc(x, y, 4, 0, Math.PI * 2);
        ctx.fill();
        ctx.globalAlpha *= .11;
        ctx.beginPath();
        ctx.arc(x, y, 12, 0, Math.PI * 2);
        ctx.fill();
    }
    ctx.restore();
}

// Two inclined orbits, with the home planet occluding the far halves.
function drawOrbits(x, y, radius, progress) {
    ctx.save();
    ctx.translate(x, y);
    ctx.lineWidth = 1;
    for (const direction of [-1, 1]) {
        ctx.save();
        ctx.rotate(direction * (.1 + .23 * progress));
        const major = radius * (1.24 + direction * .07);
        const minor = radius * (1.03 - .7 * progress);
        ctx.strokeStyle = '#b7deff';
        ctx.globalAlpha = .22;
        ctx.beginPath();
        ctx.ellipse(0, 0, major, minor, 0, 0, Math.PI * 2);
        ctx.stroke();
        for (let i = 0; i < 8; i++) {
            const phase = direction * (time * .046 + .15 + progress * 2) + i * Math.PI / 4;
            const sx = major * Math.cos(phase), sy = minor * Math.sin(phase);
            ctx.fillStyle = '#edfaff';
            ctx.globalAlpha = .95;
            ctx.beginPath();
            ctx.arc(sx, sy, 2, 0, Math.PI * 2);
            ctx.fill();
            ctx.globalAlpha = .13;
            ctx.beginPath();
            ctx.arc(sx, sy, 7, 0, Math.PI * 2);
            ctx.fill();
        }
        ctx.restore();
    }
    ctx.restore();
}

function draw(now) {
    frame = null;
    if (!visible || !width || document.hidden) return;
    const scroll = clamp(-voyage.getBoundingClientRect().top / end.distance);
    if (!paused) {
        requestDraw();
        if (scroll === previousScroll && now - last < 1000 / 36) return;
        time += Math.min(.075, (now - last) / 1000);
        last = now;
        eyeX = mix(eyeX, pointerX, .1);
        eyeY = mix(eyeY, pointerY, .1);
    }
    previousScroll = scroll;
    const progress = paused ? Number(scroll > .5) : smooth(clamp(scroll * 1.25));
    const leaving = scroll > .2;
    flight.style.opacity = leaving ? 0 : clamp(1 - scroll * 5);
    if (flight.inert !== leaving) flight.inert = leaving;
    const launch = paused ? 0 : (1 - clamp(time / 1.5)) ** 3 * (1 - progress);
    const zoom = 1 + launch * .24 + progress * .12;
    nebula.style.transform = `translate(${eyeX * 10}px,${eyeY * 8}px) scale(${zoom + .02})`;
    nebula.style.opacity = 1 - progress * .7;
    drawStars(progress, launch);
    drawVictor(progress);

    // Interpolate radius geometrically so the camera covers equal fractions
    // of the remaining distance. Anchor the near edge, not the distant center.
    const initial = Math.max(width * 1.04, height * .83);
    const radius = initial * Math.pow(end.radius / initial, progress);
    const x = mix(width / 2 + eyeX * 20, end.x, progress);
    const top = mix(height * (.72 + launch * .16), end.y - end.radius, progress);
    const move = paused ? 0 : smooth(scroll);
    const targetX = end.x + end.radius * .89;
    const targetY = end.y - end.radius * .57;
    const arc = Math.sin(move * Math.PI);
    const dx = move * (targetX - end.startX) - arc * width * .14;
    const dy = move * (targetY - end.startY) + scroll * end.distance * (paused ? 0 : 1) - arc * height * .15;
    walker.style.transform = `translate(${dx}px, ${dy}px) rotate(${arc * -30}deg) scale(${1 - move * .42})`;
    globe.style.opacity = planet ? 1 : 1 - clamp((progress - .55) / .4);
    if (planet) {
        drawOrbits(x, top + radius, radius, progress);
        planet(x * scale, (top + radius) * scale, radius * scale,
            .35 + time * .009 + progress * 1.8 + eyeX * .035, progress);
        globe.classList.add('ready');
    }
}

function requestDraw() {
    if (!frame) frame = requestAnimationFrame(draw);
}

function setPaused(value) {
    paused = value;
    if (paused) time = Math.max(1.5, time);
    voyage.classList.toggle('paused', paused);
    motion.setAttribute('aria-label', paused ? 'Play motion' : 'Pause motion');
    motion.firstElementChild.className = paused ? 'bi bi-play' : 'bi bi-pause';
    requestDraw();
}

voyage.addEventListener('pointermove', event => {
    if (!width || event.pointerType === 'touch') return;
    pointerX = event.clientX / width - .5;
    pointerY = event.clientY / height - .5;
});
voyage.onpointerleave = () => { pointerX = pointerY = 0; };
motion.hidden = false;
motion.onclick = () => setPaused(!paused);
reduced.onchange = () => setPaused(reduced.matches);
setPaused(paused);
const resize = new ResizeObserver(measure);
resize.observe(voyage);
resize.observe(space);
resize.observe(destination);
new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    requestDraw();
}).observe(voyage);
document.addEventListener('visibilitychange', requestDraw);
window.addEventListener('scroll', () => { if (paused && visible) requestDraw(); }, { passive: true });

globe.addEventListener('webglcontextlost', event => {
    event.preventDefault();
    planet = null;
    voyage.classList.add('fallback');
    globe.classList.remove('ready');
    requestDraw();
});
globe.addEventListener('webglcontextrestored', () => {
    planet = createHorizon(globe);
    voyage.classList.toggle('fallback', !planet);
    requestDraw();
});

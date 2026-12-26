import { useEffect, useRef } from 'react';
import { play } from '../sound';

/**
 * The display over a finished puzzle: the player app's fireworks (`ui-app/src/Fireworks.tsx`), cut
 * down — same physics, same palette read off the symbol colours, same rule that somebody who asked
 * for less motion gets the chord and not the show — and played for longer, because a cube is a
 * longer thing to have finished.
 */

const LAUNCH_MS = 7000;
const INTERVAL_MS = 380;
const GRAVITY = 0.00019;
const DRAG = 0.9985;

interface Particle {
  x: number;
  y: number;
  vx: number;
  vy: number;
  life: number;
  maxLife: number;
  color: string;
  size: number;
  shell: boolean;
}

export function Fireworks() {
  const ref = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const canvas = ref.current;
    if (!canvas || window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) return;
    let ctx: CanvasRenderingContext2D | null = null;
    try {
      ctx = canvas.getContext('2d');
    } catch {
      return;
    }
    if (!ctx) return;

    // read inside the lab: the tokens are on its shadow host, not on the document
    const style = getComputedStyle(canvas);
    const colors = [1, 2, 3, 4, 5, 7, 8].map((i) => style.getPropertyValue(`--symbol-${i}`).trim() || '#ffd166');
    colors.push(style.getPropertyValue('--gold').trim() || '#ffd166');
    const stacking: GlobalCompositeOperation = document.documentElement.dataset.theme === 'light' ? 'source-over' : 'lighter';
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    let width = 0;
    let height = 0;
    const resize = () => {
      width = canvas.clientWidth;
      height = canvas.clientHeight;
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
      ctx!.setTransform(dpr, 0, 0, dpr, 0, 0);
    };
    resize();
    window.addEventListener('resize', resize);

    const pan = (x: number) => (width > 0 ? (x / width - 0.5) * 1.2 : 0);
    const particles: Particle[] = [];
    const started = performance.now();
    let nextLaunch = started + 100;
    let last = started;
    let frame = 0;
    const pick = () => colors[Math.floor(Math.random() * colors.length)]!;

    const launch = (now: number) => {
      const x = width * (0.1 + Math.random() * 0.8);
      const apex = height * (0.12 + Math.random() * 0.36);
      const fuse = 620 + Math.random() * 360;
      const vy = -((height - apex) / fuse + (GRAVITY * fuse) / 2);
      particles.push({ x, y: height, vx: (Math.random() - 0.5) * 0.04, vy, life: fuse, maxLife: fuse, color: pick(), size: 1.9, shell: true });
      play('launch', { pan: pan(x) });
      nextLaunch = now + INTERVAL_MS * (0.5 + Math.random() * 0.9);
    };

    const burst = (shell: Particle) => {
      const count = 80 + Math.floor(Math.random() * 60);
      const power = 0.18 + Math.random() * 0.13;
      const second = Math.random() < 0.4 ? pick() : shell.color;
      play('burst', { pan: pan(shell.x) });
      for (let i = 0; i < count; i++) {
        const angle = (i / count) * Math.PI * 2 + Math.random() * 0.3;
        const speed = power * (0.35 + Math.sqrt(Math.random()) * 0.65);
        const life = 900 + Math.random() * 900;
        particles.push({
          x: shell.x,
          y: shell.y,
          vx: Math.cos(angle) * speed,
          vy: Math.sin(angle) * speed,
          life,
          maxLife: life,
          color: i % 2 === 0 ? shell.color : second,
          size: 1.1 + Math.random() * 1.5,
          shell: false,
        });
      }
    };

    const step = (now: number) => {
      const dt = Math.min(now - last, 34);
      last = now;
      if (now < started + LAUNCH_MS && now >= nextLaunch) launch(now);

      ctx!.globalCompositeOperation = 'destination-out';
      ctx!.fillStyle = `rgba(0, 0, 0, ${1 - Math.pow(0.86, dt / 16)})`;
      ctx!.fillRect(0, 0, width, height);
      ctx!.globalCompositeOperation = stacking;

      for (let i = particles.length - 1; i >= 0; i--) {
        const p = particles[i]!;
        p.life -= dt;
        if (p.life <= 0) {
          if (p.shell) burst(p);
          particles.splice(i, 1);
          continue;
        }
        p.vy += GRAVITY * dt;
        if (!p.shell) {
          const kept = Math.pow(DRAG, dt);
          p.vx *= kept;
          p.vy *= kept;
        }
        p.x += p.vx * dt;
        p.y += p.vy * dt;
        ctx!.globalAlpha = p.shell ? 0.9 : Math.min(1, (p.life / p.maxLife) * 1.6);
        ctx!.fillStyle = p.color;
        ctx!.beginPath();
        ctx!.arc(p.x, p.y, p.size, 0, Math.PI * 2);
        ctx!.fill();
      }
      ctx!.globalAlpha = 1;
      ctx!.globalCompositeOperation = 'source-over';
      if (particles.length > 0 || now < started + LAUNCH_MS) frame = requestAnimationFrame(step);
    };
    frame = requestAnimationFrame(step);

    return () => {
      cancelAnimationFrame(frame);
      window.removeEventListener('resize', resize);
    };
  }, []);

  return <canvas ref={ref} className="fireworks" aria-hidden="true" />;
}

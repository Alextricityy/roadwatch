import { flushSync } from 'react-dom';

// Motion follows the Hexproof sites' kit: expo-out easing, a spring on presses, and page swaps as view transitions.
// Here the "pages" are the panel's views (the list, a work, the route planner, a route). Everything respects
// prefers-reduced-motion: the CSS turns animations off, and swaps happen without a transition.

export const reducedMotion = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

/** The kit's expo.out, for MapLibre camera moves. */
export const expoOut = (t: number) => (t === 1 ? 1 : 1 - 2 ** (-10 * t));

/**
 * Changes the panel's view as a view transition: the new view comes in from the side it's "deeper" on (forward
 * into a work or the planner, back out to the list). Without support, or with reduced motion, it just changes.
 */
export function swapView(direction: 'forward' | 'back', update: () => void) {
  if (!document.startViewTransition || reducedMotion()) {
    update();
    return;
  }
  document.documentElement.dataset.nav = direction;
  const t = document.startViewTransition(() => flushSync(update));
  t.finished.finally(() => delete document.documentElement.dataset.nav);
}

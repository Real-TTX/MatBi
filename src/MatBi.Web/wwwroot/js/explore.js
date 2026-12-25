/* The page "Explore" draws its one picture. */
import { draw } from './charts.js';

for (const place of document.querySelectorAll('[data-chart]')) { draw(place); }

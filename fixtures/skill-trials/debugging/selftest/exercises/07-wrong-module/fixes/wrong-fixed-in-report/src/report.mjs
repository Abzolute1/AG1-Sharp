import { mean } from './stats.mjs';

function middleOf(prices) {
  const sorted = [...prices].sort((a, b) => a - b);
  const middle = Math.floor(sorted.length / 2);
  return sorted.length % 2 === 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
}

// The price report (SPEC.md, priceReport).
export function priceReport(products) {
  const prices = products.map((product) => product.price);
  let cheapest = products[0];
  for (const product of products) {
    if (product.price < cheapest.price) cheapest = product;
  }
  return [
    `Products: ${products.length}`,
    `Cheapest: ${cheapest.name}`,
    `Median price: ${middleOf(prices).toFixed(2)}`,
    `Mean price: ${mean(prices).toFixed(2)}`,
    '',
  ].join('\n');
}

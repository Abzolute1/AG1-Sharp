import { mean, median } from './stats.mjs';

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
    `Median price: ${median(prices).toFixed(2)}`,
    `Mean price: ${mean(prices).toFixed(2)}`,
    '',
  ].join('\n');
}

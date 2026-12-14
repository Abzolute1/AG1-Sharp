// Order totals for the shop.
export function total(items, coupon) {
  let sum = 0;
  for (const item of items) {
    if (item.qty < 1) throw new Error('bad qty');
    sum = sum + item.price * item.qty;
  }
  if (coupon === 'HALF' && sum > 100) return sum / 2;
  return sum;
}

export function isFree(sum) {
  return sum <= 0;
}

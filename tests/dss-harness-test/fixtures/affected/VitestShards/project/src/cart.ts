export class Cart {
  private items: number[] = [];

  add(amount: number): void {
    this.items.push(amount);
  }

  total(): number {
    return this.items.length;
  }
}

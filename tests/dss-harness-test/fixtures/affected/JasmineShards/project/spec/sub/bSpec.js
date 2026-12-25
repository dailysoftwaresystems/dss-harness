describe('order', function () {
  it('adds', function () {
    expect(globalThis.helperRan).toBeTrue();
  });

  it('multiplies', function () {
    expect(2 * 3).toBe(6);
  });
});

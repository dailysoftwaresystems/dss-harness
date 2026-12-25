describe('cart', () => {
  let cart;

  beforeEach(() => {
    cart = [];
  });

  it('adds', () => {
    cart.push(1);
    expect(cart).to.have.length(1);
  });

  it('removes', () => {
    expect(cart).to.have.length(0);
  });

  context('when empty', () => {
    it('counts nothing', () => {
      expect(cart).to.have.length(0);
    });
  });

  it('waits', () => {
    cy.wrap(Promise.resolve()).then(() => {
      expect(true).to.be.true;
    });
  });

  it('is pending', function () {
    this.skip();
  });

  specify('is the same by alias', () => {
    expect(true).to.be.true;
  });
});

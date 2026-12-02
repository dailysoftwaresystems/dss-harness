describe('cart', function () {
  let cart;

  beforeAll(function () { cart = []; });
  beforeEach(function () { cart = []; });
  afterEach(function () { cart = []; });

  it('adds', function () {
    cart.push(1);
    expect(cart.length).toBe(1);
  });

  it('removes', function () {
    expect(cart.length).toBe(0);
  });

  describe('when empty', function () {
    it('counts nothing', function () {
      expect(cart.length).toBe(0);
    });

    describe('deeply', function () {
      it('counts nothing', function () {
        expect(cart.length).toBe(0);
      });
    });
  });

  it('waits', async function () {
    await Promise.resolve();
    expect(true).toBe(true);
  });

  it('fails', function () {
    expect(1).toBe(2);
  });

  it('is pending by name', function () {
    pending('not today');
  });
});

describe('pending', function () {
  xit('is pending by xit', function () {
    fail('it ran');
  });

  xdescribe('a pending group', function () {
    it('never runs', function () {
      fail('it ran');
    });
  });
});

describe('special (chars) [here] + * ? ^ $ | \\ /', function () {
  it('a.b|c (d) [e] f+ g* h? i$ j^ k\\l /m', function () {
    expect(true).toBe(true);
  });

  it('adds', function () {
    expect(true).toBe(true);
  });

  it('adds more', function () {
    expect(true).toBe(true);
  });

  it('caf\u00e9 \u2713', function () {
    expect(true).toBe(true);
  });
});

describe('rows', function () {
  for (const row of ['a|b', 'c & d']) {
    it('holds ' + row, function () {
      expect(row.length).toBeGreaterThan(0);
    });
  }
});

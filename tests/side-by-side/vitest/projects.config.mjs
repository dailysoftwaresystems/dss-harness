// The files of one project run one at a time, once every other's have ended; the other's run side by side.
export default {
  test: {
    projects: [
      { test: { name: 'held', include: ['held/**/*.test.js'], maxWorkers: 1 } },
      { test: { name: 'free', include: ['free/**/*.test.js'] } },
    ],
  },
};

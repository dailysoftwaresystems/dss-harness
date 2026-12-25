// Run by path from the tools, with nothing installed here: so no import of vitest's, and its globals.
export default {
  test: {
    globals: true,
    include: ['src/**/*.spec.ts'],
  },
};

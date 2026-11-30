import js from '@eslint/js';
import globals from 'globals';
import tseslint from 'typescript-eslint';
import reactHooks from 'eslint-plugin-react-hooks';

export default tseslint.config(
  { ignores: ['dist', 'playwright-report', 'test-results'] },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    files: ['**/*.{ts,tsx}'],
    languageOptions: { globals: { ...globals.browser, ...globals.node } },
    plugins: { 'react-hooks': reactHooks },
    rules: {
      'react-hooks/rules-of-hooks': 'error',
      'react-hooks/exhaustive-deps': 'error',
    },
  },
  // Dependency direction: app and pages -> features -> components -> lib and api.
  {
    // A page is a route. Anything two pages need belongs in features/.
    files: ['src/pages/**'],
    ignores: ['**/*.test.*'],
    rules: {
      'no-restricted-imports': ['error', { patterns: [{ regex: '(^\\./[A-Z]\\w*$)|(/pages/)', message: 'Pages must not be imported here. Move shared code into src/features.' }] }],
    },
  },
  {
    files: ['src/features/**'],
    rules: { 'no-restricted-imports': ['error', { patterns: [{ regex: '/pages/', message: 'Features must not depend on pages.' }] }] },
  },
  {
    files: ['src/components/**', 'src/lib/**', 'src/api/**'],
    ignores: ['**/*.test.*'],
    rules: {
      'no-restricted-imports': ['error', { patterns: [{ regex: '/(pages|features|app)/', message: 'Shared code must not depend on features, pages or the app shell.' }] }],
    },
  },
);

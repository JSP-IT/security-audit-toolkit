import js from '@eslint/js';
import a11y from 'eslint-plugin-jsx-a11y';
import hooks from 'eslint-plugin-react-hooks';
import ts from 'typescript-eslint';

export default ts.config(
  { ignores: ['node_modules', 'test-results', 'playwright-report', 'src/api/types.ts'] },
  js.configs.recommended,
  ...ts.configs.strict,
  { files: ['**/*.{ts,tsx}'], ...a11y.flatConfigs.recommended },
  { files: ['**/*.{ts,tsx}'], rules: { 'jsx-a11y/label-has-associated-control': ['error', { depth: 4 }] } },
  { files: ['**/*.{ts,tsx}'], ...hooks.configs.flat.recommended },
  { files: ['public/*.js'], languageOptions: { globals: { document: 'readonly', localStorage: 'readonly', location: 'readonly', URLSearchParams: 'readonly' } } },
  { files: ['**/*.mjs', 'eslint.config.js'], languageOptions: { globals: { console: 'readonly', process: 'readonly', URL: 'readonly' } } },
);

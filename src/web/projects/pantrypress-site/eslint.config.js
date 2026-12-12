// @ts-check
const { defineConfig } = require('eslint/config');
const rootConfig = require('../../eslint.config.js');
const ssrSafety = require('../../eslint.ssr-safety.js');

const boundary = 'The public site imports @pantrypress/ui/themes only (PP-D07).';
const trustedHtmlMessage =
  "Only page-data/body-html.ts inserts HTML, and only page data's sanitized segments (RND-002, PP7.3).";
// Every way script can turn a string into markup, by name, as a property, a string, or a template literal's text.
const htmlWriters =
  'innerHTML|outerHTML|insertAdjacentHTML|setHTMLUnsafe|parseHTMLUnsafe|createContextualFragment|DOMParser|srcdoc';
const trustedHtml = [
  { selector: 'Identifier[name=/^bypassSecurityTrust/]', message: trustedHtmlMessage },
  { selector: `Identifier[name=/^(?:${htmlWriters})$/]`, message: trustedHtmlMessage },
  { selector: `Literal[value=/^(?:${htmlWriters})$/]`, message: trustedHtmlMessage },
  { selector: `TemplateElement[value.raw=/^(?:${htmlWriters})$/]`, message: trustedHtmlMessage },
];
const noEditor =
  'The block editor is admin-only (PP5.7, RND-007): the public site never imports TipTap.';

module.exports = defineConfig([
  ...rootConfig,
  {
    files: ['**/*.ts'],
    rules: {
      '@angular-eslint/directive-selector': [
        'error',
        {
          type: 'attribute',
          prefix: 'pps',
          style: 'camelCase',
        },
      ],
      '@angular-eslint/component-selector': [
        'error',
        {
          type: 'element',
          prefix: 'pps',
          style: 'kebab-case',
        },
      ],
    },
  },
  // PP-D07, PP-D08: the public site uses @pantrypress/ui/themes only; admin code never reaches the SSR bundle.
  {
    files: ['**/*.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          paths: [{ name: '@pantrypress/ui', message: boundary }],
          patterns: [
            { group: ['**/pantrypress-admin/**', '**/pantrypress-ui/src/**'], message: boundary },
            { group: ['@tiptap/*', 'prosemirror-*'], message: noEditor },
          ],
        },
      ],
    },
  },
  {
    files: ['**/*.ts'],
    ignores: ['**/*.spec.ts'],
    rules: ssrSafety,
  },
  // RND-002, PP7.3: HTML reaches a page only as page data's sanitized segments, through the one directive that trusts
  // them. A later block's rule replaces an earlier one's, so this one keeps SSR safety's selectors beside its own.
  {
    files: ['**/*.ts'],
    ignores: ['**/*.spec.ts', '**/pantrypress-site/src/app/page-data/body-html.ts'],
    rules: {
      'no-restricted-syntax': [...ssrSafety['no-restricted-syntax'], ...trustedHtml],
    },
  },
  {
    files: ['**/*.spec.ts'],
    ignores: ['**/pantrypress-site/src/app/page-data/body-html.spec.ts'],
    rules: {
      'no-restricted-syntax': ['error', ...trustedHtml],
    },
  },
]);

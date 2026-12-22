import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '@pantrypress/ui/themes';
import { PageDataDocument } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';

// PP7.4: page data carries a site's theme snapshot (PP7.2b), and @pantrypress/ui/themes gives every one of its tokens a
// default and a mode. The two must name the same tokens, or a snapshot value would be written where nothing reads it.
describe('the theme page data carries', () => {
  const documents: readonly PageDataDocument[] = Object.values(pageDataExamples);

  it.each(documents.map((document) => [document.page.kind, document] as const))(
    'names exactly the token contract in the %s example',
    (_, document) => {
      const { light, dark, shared } = document.site.theme.tokens;
      expect(Object.keys(light).sort()).toEqual(
        THEME_COLOR_ROLES.map((role) => `--L-${role}`).sort(),
      );
      expect(Object.keys(dark).sort()).toEqual(
        THEME_COLOR_ROLES.map((role) => `--D-${role}`).sort(),
      );
      expect(Object.keys(shared).sort()).toEqual([...THEME_SHARED_TOKENS].sort());
    },
  );

  it.each(documents.map((document) => [document.page.kind, document] as const))(
    'sets a mode the token sheet resolves in the %s example',
    (_, document) => {
      expect(['auto', 'light', 'dark']).toContain(document.site.theme.attributes['data-mode']);
    },
  );
});

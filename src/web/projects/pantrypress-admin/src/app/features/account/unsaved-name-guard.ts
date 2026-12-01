import type { CanDeactivateFn } from '@angular/router';
import type { YourName } from './your-name';

/**
 * The name screen's unsaved-changes guard (PP5.19b): leaving with a name typed and not saved asks first, because this
 * screen keeps no draft and saving is a press. Staying is the default answer; leaving keeps the saved name as it was.
 */
export const unsavedNameGuard: CanDeactivateFn<YourName> = (screen) => screen.canLeave();

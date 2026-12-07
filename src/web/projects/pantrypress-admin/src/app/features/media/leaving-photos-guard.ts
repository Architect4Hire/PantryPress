import type { CanDeactivateFn } from '@angular/router';
import type { PhotoLibrary } from './photo-library';

/**
 * The photo library's leave guard (PP6.9): leaving while photos are still being sent stops them, and a photo's words not
 * yet saved stay only on this device, so the screen asks first. Staying is the default answer.
 */
export const leavingPhotosGuard: CanDeactivateFn<PhotoLibrary> = (library) => library.canLeave();

import type { CanDeactivateFn } from '@angular/router';
import type { PostEditor } from './post-editor';

/**
 * The post editor's unsaved-changes guard (POST-003, PP5.11): leaving a post with a change the server does not have yet
 * waits a moment for the save on its way, then asks. Staying is the default answer; leaving keeps the change on this
 * device, where the editor picks it up next time.
 */
export const unsavedPostGuard: CanDeactivateFn<PostEditor> = (editor) => editor.canLeave();

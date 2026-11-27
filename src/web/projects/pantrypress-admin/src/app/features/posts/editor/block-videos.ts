import type { VideoProvider } from '../../../core/posts/block-document';

/** A video as a post holds it: a host on the allow-list and that host's id for it, never an address or embed code. */
export interface BlockVideo {
  readonly provider: VideoProvider;
  readonly videoId: string;
}

export type VideoProblem = 'empty' | 'not-allowed' | 'no-video' | 'private';

export type VideoReading =
  | { readonly ok: true; readonly video: BlockVideo }
  | { readonly ok: false; readonly problem: VideoProblem };

/** What the video dialog says for each problem, in the blogger's words. */
export const VIDEO_PROBLEMS: Readonly<Record<VideoProblem, string>> = {
  empty: "Paste the video's address from YouTube or Vimeo.",
  'not-allowed':
    'A post can show videos from YouTube and Vimeo. Paste an address from one of them.',
  'no-video': "That address doesn't name a video. Copy the address of the video's own page.",
  private:
    "Private Vimeo videos can't be shown yet. Make the video public on Vimeo, then paste its address.",
};

const YOUTUBE_HOSTS = new Set([
  'youtube.com',
  'www.youtube.com',
  'm.youtube.com',
  'music.youtube.com',
  'youtube-nocookie.com',
  'www.youtube-nocookie.com',
]);
const YOUTU_BE = new Set(['youtu.be', 'www.youtu.be']);
const VIMEO_HOSTS = new Set(['vimeo.com', 'www.vimeo.com', 'player.vimeo.com']);

// The server's own rules (`BlockVideos`, PP5.2): an 11-character YouTube id, a Vimeo id of 1 to 12 digits not starting 0.
const YOUTUBE_ID = /^[A-Za-z0-9_-]{11}$/;
const VIMEO_ID = /^[1-9][0-9]{0,11}$/;

/**
 * Reads the address of a video on YouTube or Vimeo - a watch page, a short link, a Short, an embed, or the address an
 * `<iframe>` names - as the host and the id a post stores (PP5.9). Anything else is refused: another host, or an address
 * on an allowed host that names no video. The embed itself is built from host and id when the page is drawn (PP7.3).
 */
export function readVideo(typed: string | null): VideoReading {
  const text = (typed ?? '').trim();
  if (text === '') {
    return { ok: false, problem: 'empty' };
  }
  let url: URL;
  try {
    url = new URL(
      /^[a-z][a-z0-9+.-]*:/i.test(text) ? text : `https://${text.replace(/^\/\//, '')}`,
    );
  } catch {
    return { ok: false, problem: 'not-allowed' };
  }
  if (url.protocol !== 'https:' && url.protocol !== 'http:') {
    return { ok: false, problem: 'not-allowed' };
  }
  const host = url.hostname.toLowerCase();
  const parts = url.pathname.split('/').filter((part) => part !== '');
  if (YOUTUBE_HOSTS.has(host)) {
    const id =
      parts[0] === 'watch'
        ? url.searchParams.get('v')
        : ['embed', 'shorts', 'live', 'v'].includes(parts[0] ?? '')
          ? (parts[1] ?? null)
          : null;
    return found('youtube', id, YOUTUBE_ID);
  }
  if (YOUTU_BE.has(host)) {
    return found('youtube', parts[0] ?? null, YOUTUBE_ID);
  }
  if (VIMEO_HOSTS.has(host)) {
    // vimeo.com/76979871, vimeo.com/channels/staffpicks/76979871, player.vimeo.com/video/76979871
    const id = [...parts].reverse().find((part) => /^\d+$/.test(part)) ?? null;
    // vimeo.com/76979871/abc123 and ?h=abc123 are a private video's hash, which a host and an id cannot carry.
    const at = id === null ? -1 : parts.lastIndexOf(id);
    if (id !== null && (parts.length > at + 1 || url.searchParams.has('h'))) {
      return { ok: false, problem: 'private' };
    }
    return found('vimeo', id, VIMEO_ID);
  }
  return { ok: false, problem: 'not-allowed' };
}

function found(provider: VideoProvider, id: string | null, shape: RegExp): VideoReading {
  return id !== null && shape.test(id)
    ? { ok: true, video: { provider, videoId: id } }
    : { ok: false, problem: 'no-video' };
}

/** The address of a video's own page, for the dialog to show what a block holds. */
export function videoAddress(video: BlockVideo): string {
  return video.provider === 'youtube'
    ? `https://www.youtube.com/watch?v=${video.videoId}`
    : `https://vimeo.com/${video.videoId}`;
}

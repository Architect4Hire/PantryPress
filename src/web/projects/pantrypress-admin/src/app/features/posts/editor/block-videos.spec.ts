import { readVideo, videoAddress } from './block-videos';

describe('reading a video address (PP5.9)', () => {
  it.each([
    ['https://www.youtube.com/watch?v=dQw4w9WgXcQ', 'youtube', 'dQw4w9WgXcQ'],
    ['youtube.com/watch?v=dQw4w9WgXcQ&t=42s', 'youtube', 'dQw4w9WgXcQ'],
    ['https://m.youtube.com/watch?v=dQw4w9WgXcQ', 'youtube', 'dQw4w9WgXcQ'],
    ['https://youtu.be/dQw4w9WgXcQ?si=abc', 'youtube', 'dQw4w9WgXcQ'],
    ['https://www.youtube.com/shorts/dQw4w9WgXcQ', 'youtube', 'dQw4w9WgXcQ'],
    ['https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ', 'youtube', 'dQw4w9WgXcQ'],
    ['  https://vimeo.com/76979871  ', 'vimeo', '76979871'],
    ['https://vimeo.com/channels/staffpicks/76979871', 'vimeo', '76979871'],
    ['https://player.vimeo.com/video/76979871', 'vimeo', '76979871'],
  ])('reads %s', (typed, provider, videoId) => {
    expect(readVideo(typed)).toEqual({ ok: true, video: { provider, videoId } });
  });

  it.each([
    ['', 'empty'],
    ['https://www.dailymotion.com/video/x7tgad0', 'not-allowed'],
    ['https://evil.example/watch?v=dQw4w9WgXcQ', 'not-allowed'],
    ['javascript:alert(1)', 'not-allowed'],
    ['<iframe src="https://youtube.com/embed/x">', 'not-allowed'],
    ['https://www.youtube.com/watch?v=short', 'no-video'],
    ['https://www.youtube.com/channel/UC123', 'no-video'],
    ['https://youtu.be/dQw4w9WgXcQ"onload', 'no-video'],
    ['https://vimeo.com/0123', 'no-video'],
    ['https://vimeo.com/1234567890123', 'no-video'],
    ['https://vimeo.com/76979871/abc123def', 'private'],
    ['https://player.vimeo.com/video/76979871?h=abc123', 'private'],
  ])('refuses %s (%s)', (typed, problem) => {
    expect(readVideo(typed)).toEqual({ ok: false, problem });
  });

  it('gives back an address that reads as the same video', () => {
    for (const video of [
      { provider: 'youtube', videoId: 'dQw4w9WgXcQ' },
      { provider: 'vimeo', videoId: '76979871' },
    ] as const) {
      expect(readVideo(videoAddress(video))).toEqual({ ok: true, video });
    }
  });
});

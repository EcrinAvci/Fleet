import {
  banner,
  clockTime,
  RECONNECTING_GRACE_MS,
  relativeTime,
} from '../format';

const now = Date.parse('2026-11-26T12:00:00Z');
const ago = (ms: number) => new Date(now - ms).toISOString();

describe('relativeTime', () => {
  it.each([
    [null, 'never'],
    [ago(2_000), 'just now'],
    [ago(-3_000), 'just now'], // phone clock behind the server
    [ago(12_000), '12 s ago'],
    [ago(3 * 60_000 + 10_000), '3 min ago'],
    [ago(2 * 3_600_000), '2 h ago'],
    [ago(4 * 86_400_000), '4 d ago'],
    ['not a date', 'unknown'],
  ])('%s -> %s', (input, expected) => {
    expect(relativeTime(input, now)).toBe(expected);
  });
});

describe('banner', () => {
  it('is Live while live', () => {
    expect(
      banner({ live: true, notLiveSince: 0, lastLiveAt: null }, now),
    ).toEqual({
      kind: 'live',
      text: 'Live',
    });
  });

  it('says Connecting… on the first attempt and Reconnecting… after a live period', () => {
    expect(
      banner({ live: false, notLiveSince: now - 1_000, lastLiveAt: null }, now)
        .text,
    ).toBe('Connecting…');
    expect(
      banner(
        { live: false, notLiveSince: now - 1_000, lastLiveAt: now - 1_000 },
        now,
      ).text,
    ).toBe('Reconnecting…');
  });

  it('calls the data stale after the grace period', () => {
    const lost = now - RECONNECTING_GRACE_MS - 90_000; // 2 min ago
    expect(
      banner({ live: false, notLiveSince: lost, lastLiveAt: lost }, now),
    ).toEqual({
      kind: 'offline',
      text: 'Offline – data from 2 min ago',
    });
    expect(
      banner({ live: false, notLiveSince: lost, lastLiveAt: null }, now).text,
    ).toBe('Offline – cannot reach the server');
  });
});

describe('clockTime', () => {
  // Local-time based: build the inputs from local dates so the test passes in any time zone.
  const localNow = new Date(2026, 10, 26, 15, 0, 0).getTime();

  it('shows the time with seconds for today', () => {
    expect(
      clockTime(new Date(2026, 10, 26, 9, 5, 7).toISOString(), localNow),
    ).toBe('09:05:07');
  });

  it('shows day and month for another day', () => {
    expect(
      clockTime(new Date(2026, 10, 24, 23, 59, 0).toISOString(), localNow),
    ).toBe('24 Nov 23:59');
  });

  it('handles missing and invalid values', () => {
    expect(clockTime(null, localNow)).toBe('–');
    expect(clockTime('nope', localNow)).toBe('unknown');
  });
});

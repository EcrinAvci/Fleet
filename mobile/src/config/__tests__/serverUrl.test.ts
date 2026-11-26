import { normalizeServerUrl } from '../serverUrl';

describe('normalizeServerUrl', () => {
  it.each([
    ['192.168.1.20:8080', 'http://192.168.1.20:8080'],
    ['  http://192.168.1.20:8080/  ', 'http://192.168.1.20:8080'],
    ['HTTP://MyLaptop.local:8080', 'http://mylaptop.local:8080'],
    ['https://fleet.example.com', 'https://fleet.example.com'],
  ])('%s -> %s', (input, expected) => {
    expect(normalizeServerUrl(input)).toBe(expected);
  });

  it.each([
    '',
    '   ',
    'ftp://host',
    'http://host:99999',
    'http://host/api',
    'not a url',
  ])('rejects %p', input => {
    expect(normalizeServerUrl(input)).toBeNull();
  });
});

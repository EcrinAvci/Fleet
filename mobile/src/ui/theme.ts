// One small palette for the whole app. No UI kit.
export const colors = {
  background: '#F4F6F8',
  surface: '#FFFFFF',
  border: '#DDE2E7',
  text: '#16202A',
  textMuted: '#5E6B78',
  primary: '#1F6FEB',
  primaryPressed: '#1859BF',
  danger: '#C62828',
  dangerBackground: '#FDECEC',
};

export const spacing = { xs: 4, sm: 8, md: 12, lg: 16, xl: 24, xxl: 32 };

export const radius = { sm: 6, md: 10 };

export const text = {
  title: { fontSize: 26, fontWeight: '700' as const, color: colors.text },
  subtitle: { fontSize: 15, color: colors.textMuted },
  label: { fontSize: 13, fontWeight: '600' as const, color: colors.textMuted },
  body: { fontSize: 16, color: colors.text },
  small: { fontSize: 13, color: colors.textMuted },
};

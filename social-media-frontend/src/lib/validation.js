/** Client-side rules mirroring creator-service (InputRules / PasswordPolicy); the server stays authoritative. */
export const PASSWORD_MIN = 12;
export const PASSWORD_MAX = 128;
export const DISPLAY_NAME_MAX = 100;
export const EMAIL_MAX = 254;
export const NOTE_MAX = 500;

const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** @returns {string|undefined} error message for an email, or undefined when valid. */
export function validateEmail(email) {
  const value = email.trim();
  if (!value) return "Email is required.";
  if (value.length > EMAIL_MAX) return `Email must be at most ${EMAIL_MAX} characters.`;
  if (!EMAIL_PATTERN.test(value)) return "Enter a valid email address.";
  return undefined;
}

/** @returns {string|undefined} error for a new password (length only; the common-password check is server-side). */
export function validateNewPassword(password) {
  if (!password) return "Password is required.";
  if (password.length < PASSWORD_MIN) return `Password must be at least ${PASSWORD_MIN} characters.`;
  if (password.length > PASSWORD_MAX) return `Password must be at most ${PASSWORD_MAX} characters.`;
  return undefined;
}

/** @returns {string|undefined} error for a display name (1–100 chars after trimming). */
export function validateDisplayName(name) {
  const value = name.trim();
  if (!value) return "Display name is required.";
  if (value.length > DISPLAY_NAME_MAX) return `Display name must be at most ${DISPLAY_NAME_MAX} characters.`;
  return undefined;
}

/** Validates the manual Instagram connect form (mirrors InputRules.Instagram). Returns `{ field: message }`. */
export function validateInstagramConnect({ instagramUserId, username, accessToken, expiresAt }, now = new Date()) {
  const errors = {};
  if (!/^[0-9]{1,32}$/.test(instagramUserId.trim())) errors.instagramUserId = "Instagram user id must be 1-32 digits.";
  if (!/^[A-Za-z0-9._]{1,30}$/.test(username.trim())) errors.username = "Username must be 1-30 letters, digits, '.' or '_'.";
  if (!accessToken || accessToken.length > 2048 || /\s/.test(accessToken)) {
    errors.accessToken = "Access token is required (at most 2048 characters, no whitespace).";
  }
  const expiry = expiresAt ? new Date(expiresAt) : null;
  const max = new Date(now.getTime() + 365 * 24 * 60 * 60 * 1000);
  if (!expiry || Number.isNaN(expiry.getTime()) || expiry <= now || expiry > max) {
    errors.expiresAt = "Expiry must be in the future and within 365 days.";
  }
  return errors;
}

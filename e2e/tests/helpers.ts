import { expect, type Page } from '@playwright/test'

/** Demo accounts seeded in Development (see README → Demo accounts). */
export const PASSWORD = 'Demo#Password1'
export const STAFF = { email: 'staff@ticketline.test', name: 'Priya Shah' }
export const AGENT = { email: 'agent@ticketline.test', name: 'Tom Reid' }
export const ADMIN = { email: 'admin@ticketline.test', name: 'Alex Morgan' }

export async function signIn(page: Page, email: string, password = PASSWORD) {
  await page.goto('/login')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
}

export async function signInAndWait(page: Page, email: string) {
  await signIn(page, email)
  await expect(page).toHaveURL(/\/tickets/)
  await expect(page.getByRole('navigation', { name: 'Ticket views' })).toBeVisible()
}

/** A title no other run (or test) will have, so tests never depend on existing data. */
export function uniqueTitle(what: string): string {
  return `${what} (e2e ${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)})`
}

export function escapeRegExp(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

/** Raises a ticket through the "Raise a ticket" form and returns its ID. */
export async function raiseTicket(page: Page, title: string, options: { impact?: string } = {}): Promise<number> {
  await page.getByRole('link', { name: 'New ticket' }).click()
  await expect(page.getByRole('heading', { name: 'Raise a ticket' })).toBeVisible()
  await page.getByLabel('Title').fill(title)
  await page.getByLabel("What's happening?").fill('Double-sided printing jams every time. Single-sided is fine.')
  await page.getByLabel('Category').selectOption({ label: 'Printing' })
  await page.getByRole('radio', { name: /^Medium/ }).check()
  if (options.impact) {
    await page.getByLabel('Impact').selectOption(options.impact)
  }
  await page.getByRole('button', { name: 'Raise ticket' }).click()

  await expect(page).toHaveURL(/\/tickets\/\d+/)
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  return Number(/\/tickets\/(\d+)/.exec(page.url())![1])
}

/** The status pill in the open ticket's header. */
export function statusPill(page: Page) {
  return page.locator('.detail__pills .status')
}

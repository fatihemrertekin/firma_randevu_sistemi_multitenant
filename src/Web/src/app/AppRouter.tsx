import { useCallback, useEffect, useState, type ComponentType } from 'react'
import { createBrowserRouter, createMemoryRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { readLinkProof, type LinkProof } from '../features/auth/useLinkProof'
import { hasSyntheticDelivery } from '../features/auth/tenantIdentityScope'
import { NavigationEvents, type SubscribeNavigation } from './NavigationEvents'
import PublicBooking from '../features/public-booking/PublicBooking'
import { readAccess } from '../features/public-booking/publicBookingApi'
import { isTenantBookingHost, observeBookingDocument } from '../features/public-booking/bookingScope'
import WhatsAppAppointmentView, { readReminderAccess } from '../features/whatsapp/WhatsAppAppointmentView'

type ManagementView = ComponentType<{ initialProof: () => LinkProof }>

function createApplicationRouter(Management?: ManagementView) {
  const booking = isTenantBookingHost()
  const stopBooking = booking ? observeBookingDocument() : undefined
  let reminderAccess = readReminderAccess()
  const consumeReminderAccess = () => { const value = reminderAccess; reminderAccess = null; return value }
  const captureReminderAccess = () => { const next = readReminderAccess(); if (next) reminderAccess = next }
  if (typeof window !== 'undefined') {
    window.addEventListener('hashchange', captureReminderAccess)
    window.addEventListener('popstate', captureReminderAccess)
  }
  let access = readAccess()
  const captureAccess = () => { const next = readAccess(); if (next) access = next }
  if (typeof window !== 'undefined') {
    window.addEventListener('hashchange', captureAccess)
    if (booking) window.addEventListener('popstate', captureAccess)
  }
  const consumeAccess = () => { const value = access; access = null; return value }
  // Strip email proofs before the router can copy a URL into navigation state.
  let proof = booking ? null : readLinkProof()
  const consumeProof = () => { const value = proof; proof = null; return value }
  const publicScreen = <PublicBooking initialAccess={consumeAccess} />
  const reminderScreen = <WhatsAppAppointmentView initialAccess={consumeReminderAccess} />
  const routes = booking
    ? [...(hasSyntheticDelivery() ? [{ path: '/:slug/hatirlatma/:id', element: reminderScreen }] : []), { path: '*', element: publicScreen }]
    : [{ path: '/hatirlatma/:id', element: reminderScreen },
      { path: '/randevu/*', element: publicScreen },
      ...(Management ? [{ path: '*', element: <Management initialProof={consumeProof} /> }] : [])]
  const router = typeof window === 'undefined' ? createMemoryRouter(routes) : createBrowserRouter(routes)
  return { router, cleanup: () => { if (typeof window !== 'undefined') {
    window.removeEventListener('hashchange', captureAccess)
    window.removeEventListener('popstate', captureAccess)
    window.removeEventListener('hashchange', captureReminderAccess)
    window.removeEventListener('popstate', captureReminderAccess)
  }; stopBooking?.(); router.dispose() } }
}
export default function AppRouter({ management }: { management?: ManagementView }) {
  const [{ router, cleanup }] = useState(() => createApplicationRouter(management))
  const subscribe = useCallback<SubscribeNavigation>(listener => {
    let key = router.state.location.key
    return router.subscribe(state => {
      if (state.location.key === key) return
      key = state.location.key; listener(state.location)
    })
  }, [router])
  useEffect(() => cleanup, [cleanup])
  return <NavigationEvents value={subscribe}><RouterProvider router={router} /></NavigationEvents>
}

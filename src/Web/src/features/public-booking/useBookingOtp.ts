import { useRef, useState } from 'react'
import { newRequestId, RequestVerificationError } from '../../app/api'
import { BookingError, errorMessage, isBookingOtpTimes, isEmptyResponse, newBookingProof, post, type CreationProof } from './publicBookingApi'

type Attempt = { proof: CreationProof; sendId: string }
type Timings = { expiresAt: number; resendAt: number }

export default function useBookingOtp(phone: string, now: number, path = '/otp') {
  const attempt = useRef<Attempt | null>(null)
  const retrySame = useRef(false)
  const pending = useRef(false)
  const [timings, setTimings] = useState<Timings | null>(null)
  const [code, setCode] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [confirmed, setConfirmed] = useState(false)
  const [retryAt, setRetryAt] = useState(0)
  const expired = timings !== null && now >= timings.expiresAt
  const verified = confirmed && !expired

  function reset() {
    attempt.current = null
    retrySame.current = false
    setTimings(null)
    setCode('')
    setError('')
    setConfirmed(false)
    setRetryAt(0)
  }

  async function run(action: () => Promise<void>) {
    if (pending.current) return false
    pending.current = true
    setBusy(true)
    setError('')
    try { await action(); return true }
    catch (failure) {
      if (failure instanceof BookingError && failure.status === 429) setRetryAt(failure.retryAt || Date.now() + 60_000)
      setError(errorMessage(failure))
      return false
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  function send() {
    if (Date.now() < Math.max(timings?.resendAt ?? 0, retryAt)) return Promise.resolve(false)
    return run(async () => {
      if (!retrySame.current || !attempt.current) {
        const proof = expired ? await newBookingProof() : attempt.current?.proof ?? await newBookingProof()
        attempt.current = { proof, sendId: newRequestId() }
      }
      const { proof, sendId } = attempt.current
      retrySame.current = true
      setTimings(null)
      setConfirmed(false)
      setCode('')
      try {
        const value = await post(path + '/send', { ...proof, sendId, customerPhone: phone }, isBookingOtpTimes)
        setTimings({ expiresAt: Date.parse(value.expiresAt), resendAt: Date.parse(value.resendAt) })
        retrySame.current = false
      } catch (failure) {
        if (failure instanceof RequestVerificationError || failure instanceof BookingError && failure.status < 500) retrySame.current = false
        if (failure instanceof BookingError && failure.status === 403) attempt.current = null
        throw failure
      }
    })
  }

  function verify() {
    const current = attempt.current
    if (!current || !timings || Date.now() >= timings.expiresAt || !/^[0-9]{6}$/u.test(code)) return Promise.resolve(false)
    return run(async () => {
      try {
        await post(path + '/verify', { ...current.proof, sendId: current.sendId, customerPhone: phone, code }, isEmptyResponse)
      } catch (failure) {
        if (failure instanceof BookingError && failure.status === 403)
          throw new BookingError(400, 'verification_code_invalid')
        throw failure
      }
      setConfirmed(true)
      setCode('')
    })
  }

  return {
    busy, code, error, expired, issued: timings !== null, verified, reset, send, verify,
    resendSeconds: Math.max(0, Math.ceil((Math.max(timings?.resendAt ?? 0, retryAt) - now) / 1000)),
    setCode: (value: string) => { setError(''); setCode(value.replace(/[^0-9]/gu, '').slice(0, 6)) },
    proof: () => confirmed && timings && Date.now() < timings.expiresAt ? attempt.current?.proof : undefined,
  }
}

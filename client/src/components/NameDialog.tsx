import { useEffect, useRef, useState } from 'react'
import { Icon } from './Icon'

export interface NameDialogRequest {
  title: string
  initial: string
  submit: (value: string) => Promise<void>
}

export function NameDialog({
  request,
  onClose,
}: {
  request: NameDialogRequest
  onClose: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null)
  const input = useRef<HTMLInputElement>(null)
  const [value, setValue] = useState(request.initial)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => {
    dialog.current?.showModal()
    input.current?.select()
  }, [])
  return (
    <dialog
      ref={dialog}
      className="name-dialog"
      onCancel={(event) => {
        if (busy) event.preventDefault()
        else onClose()
      }}
    >
      <button
        className="icon-button modal-close"
        aria-label="Close name dialog"
        disabled={busy}
        onClick={onClose}
      >
        <Icon name="close" />
      </button>
      <span className="eyebrow">A PLACE FOR YOUR KNOWLEDGE</span>
      <h2>{request.title}</h2>
      <form
        onSubmit={async (event) => {
          event.preventDefault()
          setBusy(true)
          setError('')
          try {
            await request.submit(value.trim())
            onClose()
          } catch (e) {
            setError((e as Error).message)
            setBusy(false)
          }
        }}
      >
        <label htmlFor="workspace-name">Name</label>
        <input
          id="workspace-name"
          ref={input}
          autoFocus
          value={value}
          onChange={(event) => setValue(event.target.value)}
          maxLength={120}
          required
        />
        {error && (
          <p className="message-error" role="alert">
            {error}
          </p>
        )}
        <button className="primary" disabled={busy || !value.trim()}>
          {busy ? 'Saving…' : 'Save'}
          <Icon name="check" size={16} />
        </button>
      </form>
    </dialog>
  )
}

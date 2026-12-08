import { useEffect, useRef, useState } from 'react'
import { AnnotationMode, getDocument, GlobalWorkerOptions, TextLayer } from 'pdfjs-dist'
import type { PDFDocumentProxy, RenderTask } from 'pdfjs-dist'
import workerUrl from 'pdfjs-dist/build/pdf.worker.min.mjs?url'
import 'pdfjs-dist/web/pdf_viewer.css'
import { api } from '../api'
import type { DocumentInfo } from '../api'
import { findHighlightRanges } from '../pdfHighlight'
import { Icon } from './Icon'

GlobalWorkerOptions.workerSrc = workerUrl
export interface PdfRequest {
  documentId: string
  page: number
  quote: string
}

export function PdfViewer({
  request,
  revision,
  attaching,
  attachmentError,
  onAttach,
  onClose,
}: {
  request: PdfRequest
  revision: number
  attaching: boolean
  attachmentError: string
  onAttach: (id: string) => void
  onClose: () => void
}) {
  const dialog = useRef<HTMLDialogElement>(null),
    stage = useRef<HTMLDivElement>(null),
    paper = useRef<HTMLDivElement>(null)
  const [source, setSource] = useState<DocumentInfo | null>(null),
    [pdf, setPdf] = useState<PDFDocumentProxy | null>(null)
  const [page, setPage] = useState(request.page),
    [zoom, setZoom] = useState(1),
    [width, setWidth] = useState(600)
  const [error, setError] = useState(''),
    [rendering, setRendering] = useState(false),
    [matched, setMatched] = useState<boolean | null>(null)
  useEffect(() => {
    dialog.current?.showModal()
  }, [])
  useEffect(() => {
    let live = true
    let task: ReturnType<typeof getDocument> | undefined
    api<DocumentInfo>(`/documents/${request.documentId}`)
      .then(async (document) => {
        if (!live) return
        setSource(document)
        if (!document.hasOriginal) return
        task = getDocument({
          url: `/api/documents/${request.documentId}/original`,
          useSystemFonts: true,
        })
        const loaded = await task.promise
        if (!live) return
        setPdf(loaded)
        setPage(Math.max(1, Math.min(request.page, loaded.numPages)))
      })
      .catch((e) => {
        if (live) setError(`Cannot open the original PDF. ${(e as Error).message}`)
      })
    return () => {
      live = false
      void task?.destroy()
    }
  }, [request.documentId, request.page, revision])
  useEffect(() => {
    if (!stage.current) return
    const observer = new ResizeObserver((entries) => setWidth(entries[0].contentRect.width))
    observer.observe(stage.current)
    return () => observer.disconnect()
  }, [])
  useEffect(() => {
    if (!pdf || !paper.current) return
    let live = true,
      renderTask: RenderTask | undefined,
      layer: TextLayer | undefined
    const host = paper.current
    const canvas = document.createElement('canvas'),
      text = document.createElement('div')
    text.className = 'textLayer'
    text.setAttribute('aria-label', 'PDF page text')
    host.replaceChildren(canvas, text)
    void (async () => {
      const pdfPage = await pdf.getPage(page)
      if (!live) return
      setRendering(true)
      setMatched(null)
      setError('')
      const base = pdfPage.getViewport({ scale: 1 })
      const viewport = pdfPage.getViewport({
        scale: Math.max(0.25, Math.min(1.3, (width - 40) / base.width)) * zoom,
      })
      const pixelRatio = Math.min(window.devicePixelRatio || 1, 2)
      host.style.width = `${viewport.width}px`
      host.style.height = `${viewport.height}px`
      host.style.setProperty('--scale-factor', String(viewport.scale))
      host.style.setProperty('--total-scale-factor', String(viewport.scale))
      host.style.setProperty('--user-unit', String(pdfPage.userUnit))
      canvas.width = Math.floor(viewport.width * pixelRatio)
      canvas.height = Math.floor(viewport.height * pixelRatio)
      canvas.style.width = `${viewport.width}px`
      canvas.style.height = `${viewport.height}px`
      const textContent = await pdfPage.getTextContent()
      if (!live) return
      // Attach rejection handlers as soon as rendering starts. A resize/close may
      // cancel it while text extraction is still pending.
      renderTask = pdfPage.render({
        canvas,
        canvasContext: canvas.getContext('2d')!,
        viewport,
        transform: pixelRatio === 1 ? undefined : [pixelRatio, 0, 0, pixelRatio, 0, 0],
        annotationMode: AnnotationMode.DISABLE,
      })
      layer = new TextLayer({ textContentSource: textContent, container: text, viewport })
      await Promise.all([renderTask.promise, layer.render()])
      if (!live) return
      const ranges =
        request.quote && page === request.page
          ? findHighlightRanges(layer.textContentItemsStr, request.quote)
          : []
      for (const range of ranges) {
        const span = layer.textDivs[range.index],
          value = span.textContent ?? ''
        const mark = document.createElement('mark')
        mark.className = 'pdf-citation-highlight'
        mark.textContent = value.slice(range.start, range.end)
        span.replaceChildren(
          document.createTextNode(value.slice(0, range.start)),
          mark,
          document.createTextNode(value.slice(range.end)),
        )
      }
      setMatched(request.quote && page === request.page ? ranges.length > 0 : null)
      text.querySelector('mark')?.scrollIntoView({ block: 'center', inline: 'nearest' })
      setRendering(false)
    })().catch((e) => {
      if (live) {
        setError(`Page rendering failed. ${(e as Error).message}`)
        setRendering(false)
      }
    })
    return () => {
      live = false
      renderTask?.cancel()
      layer?.cancel()
    }
  }, [pdf, page, width, zoom, request.quote, request.page])
  return (
    <dialog ref={dialog} className="pdf-dialog" aria-labelledby="pdf-title" onCancel={onClose}>
      <header className="pdf-header">
        <div>
          <span className="eyebrow">ORIGINAL DOCUMENT</span>
          <h2 id="pdf-title">{source?.name ?? 'PDF source'}</h2>
        </div>
        <button className="icon-button" aria-label="Close PDF viewer" onClick={onClose}>
          <Icon name="close" />
        </button>
      </header>
      <div className="pdf-toolbar">
        <button
          className="secondary"
          disabled={!pdf || page <= 1}
          aria-label="Previous PDF page"
          onClick={() => setPage((current) => current - 1)}
        >
          ←
        </button>
        <label>
          Page{' '}
          <input
            type="number"
            aria-label="PDF page number"
            min={1}
            max={pdf?.numPages ?? 1}
            value={page}
            disabled={!pdf}
            onChange={(event) => {
              const next = Number(event.target.value)
              if (Number.isInteger(next) && next >= 1 && next <= (pdf?.numPages ?? 1)) setPage(next)
            }}
          />{' '}
          of {pdf?.numPages ?? '—'}
        </label>
        <button
          className="secondary"
          disabled={!pdf || page >= pdf.numPages}
          aria-label="Next PDF page"
          onClick={() => setPage((current) => current + 1)}
        >
          →
        </button>
        <span className="pdf-toolbar-spacer" />
        <button
          className="secondary"
          disabled={!pdf || zoom <= 0.6}
          aria-label="Zoom out PDF"
          onClick={() => setZoom((value) => Math.max(0.6, value - 0.2))}
        >
          −
        </button>
        <span>{Math.round(zoom * 100)}%</span>
        <button
          className="secondary"
          disabled={!pdf || zoom >= 2}
          aria-label="Zoom in PDF"
          onClick={() => setZoom((value) => Math.min(2, value + 0.2))}
        >
          +
        </button>
      </div>
      {error && (
        <div className="error-banner" role="alert">
          {error}
        </div>
      )}
      <div className="pdf-body">
        <div className="pdf-stage" ref={stage}>
          {!source && !error && <p className="pdf-loading">Opening the source…</p>}
          {source && !source.hasOriginal && (
            <div className="pdf-missing">
              <Icon name="file" size={32} />
              <h3>This PDF needs its original.</h3>
              <p>
                Earlier versions kept extracted text only. Attach the same PDF to view its pages;
                existing citations and embeddings stay intact.
              </p>
              <button
                className="secondary"
                disabled={attaching}
                onClick={() => onAttach(source.id)}
              >
                <Icon name="upload" size={16} />
                {attaching ? 'Checking original…' : 'Attach matching original'}
              </button>
              {attachmentError && (
                <p className="message-error" role="alert">
                  {attachmentError}
                </p>
              )}
            </div>
          )}
          {rendering && (
            <p className="pdf-loading" role="status">
              Rendering page…
            </p>
          )}
          <div className="pdf-paper" ref={paper} hidden={!pdf} />
        </div>
        <aside className="pdf-context">
          <span className="eyebrow">
            {request.quote ? 'RETRIEVED EVIDENCE' : 'READ THE ORIGINAL'}
          </span>
          <h3>{request.quote ? `Citation · page ${request.page}` : 'A little more context.'}</h3>
          {request.quote ? (
            <>
              <p
                className={`pdf-match-status ${matched === true ? 'is-matched' : ''}`}
                role="status"
              >
                {matched === true
                  ? 'Exact passage highlighted on the page.'
                  : matched === false
                    ? 'The exact text could not be matched visually. Compare the extracted passage below.'
                    : page !== request.page
                      ? 'Return to the cited page to see its highlight.'
                      : 'The extracted passage remains available below.'}
              </p>
              <pre className="passage">{request.quote}</pre>
              <button
                className="secondary full-width"
                disabled={!pdf || page === request.page}
                onClick={() => setPage(request.page)}
              >
                Return to cited page
              </button>
            </>
          ) : (
            <p className="small-note">
              Read the stored PDF, select text and use the page controls. Original page colors are
              preserved in both themes.
            </p>
          )}
        </aside>
      </div>
    </dialog>
  )
}

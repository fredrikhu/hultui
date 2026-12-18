# HultUI reader VM: NVDA speech spy (global plugin).
#
# Loaded from NVDA's developer scratchpad (%APPDATA%\nvda\scratchpad\globalPlugins\) in the reader VM only.
# Writes one JSON line per speech event to C:\harness\out\nvda-speech.jsonl:
#   speak  - what NVDA asked to say (speech.extensions.pre_speech, or a wrapper on speech.speech.speak)
#   queued - the processed sequence queued for synthesis (speech.extensions.pre_speechQueued)
#   synth  - what reached the synthesizer (synthDriverHandler.pre_synthSpeak, or a wrapper on its speak)
#   cancel - speech cut off (speech.extensions.speechCanceled)
# NVDA 2026.3 has every hook named first; the wrappers are for older NVDA.
# Each line carries the guest's wall-clock time in milliseconds ("t"), the text parts, the command kinds in
# order, and the priority. NVDA keeps speaking through its own voice: the spy only listens.
#
# See docs/plans/24-reader-vm.md, section 2.5.

import json
import os
import threading
import time

import globalPluginHandler
import speech
from logHandler import log

try:
	import synthDriverHandler
except ImportError:  # pragma: no cover - NVDA always has it
	synthDriverHandler = None

OUT_DIR = r"C:\harness\out"
OUT_PATH = os.path.join(OUT_DIR, "nvda-speech.jsonl")
_lock = threading.Lock()


def _now_ms():
	return int(time.time() * 1000)


def _describe(sequence):
	parts = []
	kinds = []
	seq = []
	try:
		items = list(sequence or [])
	except TypeError:
		items = [sequence]
	for item in items:
		if isinstance(item, str):
			parts.append(item)
			seq.append(item)
		else:
			name = type(item).__name__
			kinds.append(name)
			detail = name
			state = getattr(item, "state", None)
			if isinstance(state, bool):
				detail = "%s(%s)" % (name, state)
			seq.append("<%s>" % detail)
	return parts, kinds, seq


def _write(record):
	record.setdefault("t", _now_ms())
	line = json.dumps(record, ensure_ascii=False)
	with _lock:
		try:
			os.makedirs(OUT_DIR, exist_ok=True)
			with open(OUT_PATH, "a", encoding="utf-8") as f:
				f.write(line + "\n")
		except OSError:
			log.exception("speechSpy: cannot write %s" % OUT_PATH)


def _record(kind, sequence, priority=None):
	parts, kinds, seq = _describe(sequence)
	rec = {"kind": kind, "text": parts, "commands": kinds, "seq": seq}
	if priority is not None:
		rec["priority"] = str(priority)
	_write(rec)


class GlobalPlugin(globalPluginHandler.GlobalPlugin):
	def __init__(self):
		super().__init__()
		self._hooks = []
		self._origSpeak = None
		self._wrappedSynth = None
		self._origSynthSpeak = None
		ext = getattr(speech, "extensions", None)

		pre = getattr(ext, "pre_speech", None) if ext else None
		if pre is not None:
			pre.register(self._onPreSpeech)
			self._hooks.append(("pre_speech", pre, self._onPreSpeech))
		else:
			self._wrapSpeak()

		canceled = getattr(ext, "speechCanceled", None) if ext else None
		if canceled is not None:
			canceled.register(self._onCanceled)
			self._hooks.append(("speechCanceled", canceled, self._onCanceled))

		queued = getattr(ext, "pre_speechQueued", None) if ext else None
		if queued is not None:
			queued.register(self._onQueued)
			self._hooks.append(("pre_speechQueued", queued, self._onQueued))

		# The synth level: NVDA's own pre_synthSpeak (2025+), else a wrapper on the synth's speak.
		preSynth = getattr(synthDriverHandler, "pre_synthSpeak", None) if synthDriverHandler else None
		if preSynth is not None:
			preSynth.register(self._onPreSynth)
			self._hooks.append(("pre_synthSpeak", preSynth, self._onPreSynth))
		else:
			changed = getattr(synthDriverHandler, "synthChanged", None) if synthDriverHandler else None
			if changed is not None:
				changed.register(self._onSynthChanged)
				self._hooks.append(("synthChanged", changed, self._onSynthChanged))
			self._wrapSynth()

		_write({
			"kind": "spy-start",
			"hooks": [h[0] for h in self._hooks] + (["speech.speech.speak-wrapper"] if self._origSpeak else []),
			"synth": getattr(self._wrappedSynth, "name", None),
		})

	# speak level

	def _onPreSpeech(self, speechSequence=None, priority=None, **kwargs):
		_record("speak", speechSequence, priority)

	def _onQueued(self, speechSequence=None, priority=None, **kwargs):
		_record("queued", speechSequence, priority)

	def _onPreSynth(self, speechSequence=None, **kwargs):
		_record("synth", speechSequence)

	def _wrapSpeak(self):
		inner = getattr(speech, "speech", None)
		orig = getattr(inner, "speak", None) if inner else None
		if orig is None:
			log.error("speechSpy: no speech.speech.speak to wrap")
			return
		self._origSpeak = orig

		def spySpeak(speechSequence, *args, **kwargs):
			try:
				_record("speak", speechSequence, kwargs.get("priority"))
			except Exception:
				log.exception("speechSpy: speak record failed")
			return orig(speechSequence, *args, **kwargs)

		inner.speak = spySpeak
		if getattr(speech, "speak", None) is orig:
			speech.speak = spySpeak

	# synth level

	def _wrapSynth(self):
		self._unwrapSynth()
		synth = synthDriverHandler.getSynth() if synthDriverHandler else None
		if synth is None:
			return
		orig = synth.speak

		def spySynthSpeak(speechSequence, *args, **kwargs):
			try:
				_record("synth", speechSequence)
			except Exception:
				log.exception("speechSpy: synth record failed")
			return orig(speechSequence, *args, **kwargs)

		synth.speak = spySynthSpeak
		self._wrappedSynth = synth
		self._origSynthSpeak = orig

	def _unwrapSynth(self):
		if self._wrappedSynth is not None:
			try:
				del self._wrappedSynth.speak  # drops the instance attribute, the class method shows again
			except AttributeError:
				pass
		self._wrappedSynth = None
		self._origSynthSpeak = None

	def _onSynthChanged(self, synth=None, **kwargs):
		self._wrapSynth()
		_write({"kind": "synth-changed", "synth": getattr(self._wrappedSynth, "name", None)})

	def _onCanceled(self, **kwargs):
		_write({"kind": "cancel"})

	def terminate(self):
		for _name, point, handler in self._hooks:
			try:
				point.unregister(handler)
			except Exception:
				pass
		if self._origSpeak is not None:
			inner = speech.speech
			if getattr(speech, "speak", None) is inner.speak:
				speech.speak = self._origSpeak
			inner.speak = self._origSpeak
		self._unwrapSynth()
		_write({"kind": "spy-stop"})
		super().terminate()

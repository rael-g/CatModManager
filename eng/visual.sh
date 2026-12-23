#!/usr/bin/env bash
. "$(dirname "$0")/env.sh"

[ "${1:-}" = --update ] && export CMM_VISUAL_UPDATE=1

build_or_stop

start visual tests "Category=Visual"

report

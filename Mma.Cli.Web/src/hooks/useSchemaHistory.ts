import { useCallback, useRef, useState } from 'react';
import { SchemaModel } from '../types/schema';

export interface SchemaHistoryState {
  schema: SchemaModel;
  canUndo: boolean;
  canRedo: boolean;
  commit: (updater: (prev: SchemaModel) => SchemaModel) => void;
  reset: (next: SchemaModel) => void;
  undo: () => void;
  redo: () => void;
}

/**
 * Bounded undo/redo history hook for Studio ERD schemas using native structuredClone.
 */
export function useSchemaHistory(initial: SchemaModel, maxEntries = 40): SchemaHistoryState {
  const [schema, setSchema] = useState<SchemaModel>(initial);
  const undoStack = useRef<SchemaModel[]>([]);
  const redoStack = useRef<SchemaModel[]>([]);

  const commit = useCallback(
    (updater: (prev: SchemaModel) => SchemaModel) => {
      setSchema((prev) => {
        const snapshot = structuredClone(prev);
        undoStack.current = [...undoStack.current.slice(-(maxEntries - 1)), snapshot];
        redoStack.current = [];
        return updater(prev);
      });
    },
    [maxEntries]
  );

  const reset = useCallback((next: SchemaModel) => {
    undoStack.current = [];
    redoStack.current = [];
    setSchema(next);
  }, []);

  const undo = useCallback(() => {
    setSchema((current) => {
      const previous = undoStack.current.pop();
      if (!previous) return current;
      redoStack.current.push(structuredClone(current));
      return previous;
    });
  }, []);

  const redo = useCallback(() => {
    setSchema((current) => {
      const next = redoStack.current.pop();
      if (!next) return current;
      undoStack.current.push(structuredClone(current));
      return next;
    });
  }, []);

  return {
    schema,
    canUndo: undoStack.current.length > 0,
    canRedo: redoStack.current.length > 0,
    commit,
    reset,
    undo,
    redo,
  };
}
